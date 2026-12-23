using System.Reflection;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.UI;
using StatsDirect.UI.HtmlHelp;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetFocus();
    // The control that has the keys, by its type and name.
    static string Keys(){var c=Control.FromChildHandle(GetFocus());return c==null?"no control":c.GetType().Name+" "+c.Name+" in "+(c.FindForm()?.GetType().Name??"no form");}
    static TabControl Tabs(frmMain main)=>(TabControl)typeof(frmMain).GetField("tabWindows",Members)!.GetValue(main)!;
    static TabPage TabOf(frmMain main,Form window)=>Tabs(main).TabPages.Cast<TabPage>().SingleOrDefault(p=>(p.Tag as WindowInformation)?.Window==window);

    // A picture of the main window as it stands, for a look at the layout: the window's own controls, with the page of the editor
    // drawn where its browser is. Only where STATSDIRECT_GM_PICTURES names a folder.
    static async Task Picture(frmMain main,string name)
    {
        string folder=Environment.GetEnvironmentVariable("STATSDIRECT_GM_PICTURES");
        if(string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        using var page=new MemoryStream();
        await browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,page);
        page.Position=0;
        using var shot=new Bitmap(main.Width,main.Height);
        main.DrawToBitmap(shot,new Rectangle(Point.Empty,main.Size));
        using(var g=Graphics.FromImage(shot))
        using(var inner=Image.FromStream(page))
        {
            var at=browser.PointToScreen(Point.Empty);
            g.DrawImage(inner,new Rectangle(at.X-main.Left,at.Y-main.Top,browser.Width,browser.Height));
            // Printing a window to a picture does not clip a maximised document's own caption, which the screen never shows: the
            // row of tabs is drawn again over the place where that caption was printed.
            var strip=Tabs(main);
            using var row=new Bitmap(strip.Width,strip.Height);
            strip.DrawToBitmap(row,new Rectangle(Point.Empty,strip.Size));
            var corner=strip.PointToScreen(Point.Empty);
            g.DrawImage(row,corner.X-main.Left,corner.Y-main.Top);
        }
        shot.Save(Path.Combine(folder,name+".png"),ImageFormat.Png);
        Console.WriteLine("PICTURE "+name+" "+shot.Width+"x"+shot.Height+", page "+browser.Width+"x"+browser.Height);
    }

    // The editor as a document of the main window: one tab beside the workbooks, reports and scripts, with the full width of the
    // workspace. No pane, no heading row, no Pop out or Dock: Help is in the page's own toolbar, and the editor ends with its tab.
    static async Task Tab(frmMain main)
    {
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        float scale=main.DeviceDpi/96f;
        int Px(int logical)=>(int)(logical*scale);
        // As wide as the screen allows, up to 1500: every width below is worked out from the size the window really has.
        main.Size=new Size(Px(1500),Px(950));
        var mdi=main.Controls.OfType<MdiClient>().Single();
        var tabs=Tabs(main);
        var field=typeof(frmMain).GetField("graphicalModels",Members)!;
        var graphics=main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text.Replace("&","")=="Graphics");
        var command=(ToolStripMenuItem)graphics.DropDownItems.Find("graphicalModelsMenuItem",false).Single();
        var file=main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text.Replace("&","")=="File");
        ToolStripItem Merged(string name)=>file.DropDownItems.Find(name,false).SingleOrDefault();
        int fullWidth=mdi.Width;
        Check(fullWidth>=main.ClientSize.Width-Px(4),"with no tool pane open the workspace has the width of the main window");

        var view=await Editor(main,null);
        var tab=view.Window;
        Check(main.MdiChildren.OfType<frmGraphicalModels>().Single()==tab && main.ActiveMdiChild==tab && tab.WindowState==FormWindowState.Maximized,
            "Graphical models is a document window of the main window, in front and maximised");
        Check(tabs.TabPages.Count==1 && tabs.SelectedTab==TabOf(main,tab) && tabs.SelectedTab.Text=="Graphical models" && tab.Text=="Graphical models","its tab is captioned Graphical models");
        Console.WriteLine($"SIZES window {main.ClientSize.Width}, workspace {mdi.Width}x{mdi.Height}, tab {tab.ClientSize.Width}x{tab.ClientSize.Height}, editor {view.Width}x{view.Height}, page {browser.Width}x{browser.Height}, scale {scale}");
        Check(mdi.Width==fullWidth && view.Width>=mdi.ClientSize.Width-Px(4) && view.Height>=mdi.ClientSize.Height-Px(4) && browser.Bounds==view.ClientRectangle && !view.Controls.OfType<ToolStrip>().Any(),
            "the editor has the whole workspace: nothing is docked beside it, and no heading row stands above its page");
        int inner=int.Parse(await Js("return innerWidth;"));
        Check(Math.Abs(inner-browser.Width/scale)<=2,"the page is as wide as the tab ("+inner+" px)");
        await Expect("(()=>{const c=getComputedStyle(q('main')).gridTemplateColumns.split(' ').map(parseFloat);return innerWidth<=820||c.length===3&&c[1]>c[0]&&c[1]>c[2]&&c[1]>=innerWidth-610})()",
            "the diagram has the width that the two side columns leave");
        await Expect("[...document.querySelectorAll('header .tools button')].map(b=>b.textContent).join(' | ')==='How to | Help | New | Example | Open JSON | Save JSON | Export SVG | Add to report | Save in workbook'",
            "the page's own toolbar has Help beside How to, and there is no Pop out, Dock or Close");
        Check(!((ToolStrip)typeof(frmMain).GetField("toolStrip",Members)!.GetValue(main)!).Visible,"the main toolbar, which is the worksheet's, is not shown for the tab");
        Check(new[]{"graphicalModelsSave","graphicalModelsSaveAs","graphicalModelsClose","graphicalModelsPrint"}.All(n=>Merged(n) is {Enabled:true,Available:true}),
            "the File menu has Save, Save As, Close and Print for the tab in front");
        string guide=await Js("return t('#help');");
        Check(guide.Contains("The tab. Graphical models opens as a tab beside your workbooks and reports, with the full width of the window.") && guide.Contains("Closing the tab ends the editor: you are asked first if the diagram has changes that are not saved.")
            && guide.Contains("The report comes to the front to show what was added: click the Graphical models tab to return to the diagram.") && !guide.Contains("pane") && !guide.Contains("Pop out") && !guide.Contains("Dock"),
            "How to describes the tab, and no longer a pane");

        // Help: the button in the page's toolbar and the main window's Help both open the Help page, in the Help pane beside the tab.
        var appType=typeof(frmMain).Assembly.GetType("StatsDirect.UI.SdApplication")!;
        var app=appType.GetProperty("SoleInstance",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        var help=(HelpService)appType.GetField("htmlHelp",Members)!.GetValue(app)!;
        bool OnHelpPage()=>help.IsDocked && help.View?.Browser.Source?.AbsolutePath.EndsWith("/graphics/graphical_models.htm")==true;
        await Click("#example");
        await WaitJs("t('#stats').includes('5 variables')","the example diagram is drawn");
        await Picture(main,"tab-example");
        await Click("#helpPage");
        await Wait(()=>Task.FromResult(OnHelpPage()),"Help in the page's toolbar opens the Graphical models page in the Help pane");
        Check(main.ActiveMdiChild==tab && mdi.Width<fullWidth && view.Width>=mdi.ClientSize.Width-Px(4),"the tab stays in front and has the width that Help leaves");
        await WaitJs("Math.abs(innerWidth-"+(browser.Width/scale).ToString(System.Globalization.CultureInfo.InvariantCulture)+")<=2","the page follows the narrower tab");
        await Picture(main,"tab-with-help");
        help.Hide();
        Check(mdi.Width==fullWidth && view.Width>=mdi.ClientSize.Width-Px(4),"with Help closed the tab has the full width again");
        tab.ShowHelp();
        await Wait(()=>Task.FromResult(OnHelpPage()),"the main window's Help, with the tab in front, opens the same page");
        help.Hide();

        // An unsaved change is marked on the tab. Undo and Redo from the main window go to the diagram.
        string exampleTitle=await Js("return q('#title').value;");
        await Change("title","Edited title");
        await Wait(()=>Task.FromResult(tab.Text=="Graphical models *" && TabOf(main,tab).Text=="Graphical models *"),"an unsaved change is marked on the tab");
        tab.EditUndo();
        await WaitJs("q('#title').value==="+exampleTitle,"Undo from the main window undoes the change in the diagram");
        tab.EditRedo();
        await WaitJs("q('#title').value==='Edited title'","Redo brings it back");

        // File, Save and Save As with no workbook to take the diagram: both keep a JSON copy. The dialog is not opened here: what
        // the page sends for it is recorded in its place.
        Capture(view);
        var busy=typeof(GraphicalModelsView).GetField("dialogOpen",Members)!;
        exchanged=null;
        Merged("graphicalModelsSaveAs").PerformClick();
        await Wait(()=>Task.FromResult(exchanged!=null),"File, Save As sends the diagram to be saved as a JSON copy");
        Validate(exchanged);
        exchanged=null;
        Merged("graphicalModelsSave").PerformClick();
        await Wait(()=>Task.FromResult(exchanged!=null),"with no workbook to take the diagram, File, Save does the same");
        busy.SetValue(view,false);

        // The Graphics command with the tab open brings that tab to the front: there is one editor.
        var notes=(frmSpreadsheetGear)main.CreateGrid("Notes");
        Check(main.ActiveMdiChild==notes && tabs.TabPages.Count==2 && tabs.SelectedTab==TabOf(main,notes),"a new worksheet comes in front of the tab");
        command.PerformClick();
        await Wait(()=>Task.FromResult(main.ActiveMdiChild==tab && tabs.SelectedTab==TabOf(main,tab) && main.MdiChildren.OfType<frmGraphicalModels>().Count()==1 && field.GetValue(main)==view),
            "the Graphics command brings the open tab to the front, and there is still one editor");
        await Expect("t('#stats').includes('5 variables') && q('#title').value==='Edited title' && errorsForTest.length===0","the diagram and its unsaved change are as they were");
        await Expect("document.activeElement?.id!=='title'","coming to the front does not put the caret in the diagram's title");

        var asked=new List<string>();
        var seen=new List<bool>();
        bool answer=false;
        var question=GraphicalModelsView.Confirm;
        const string sentence="Discard your unsaved diagram changes and close? Choose No to return to the diagram and save it.";
        // The main window's own closing handler, followed by one that keeps the fixture's main window open and records what it saw.
        var closing=(FormClosingEventHandler)typeof(frmMain).GetMethod("frmMain_FormClosing",Members)!.CreateDelegate(typeof(FormClosingEventHandler),main);
        FormClosingEventHandler keep=(_,e)=>{seen.Add(e.Cancel);e.Cancel=true;};
        GraphicalModelsView.Confirm=(_,text)=>{asked.Add(text);return answer;};
        try
        {
            // Closing the tab with unsaved changes asks. No returns to the diagram; Yes closes the tab and ends the editor.
            notes.Activate();
            tab.Close();
            Check(asked.SequenceEqual(new[]{sentence}) && !tab.IsDisposed && !view.IsDisposed && tabs.TabPages.Count==2 && main.ActiveMdiChild==tab,
                "closing the tab with unsaved diagram changes asks, and No returns to the diagram");
            await Expect("q('#title').value==='Edited title'","the unsaved change is still there");
            answer=true;
            tab.Close();
            Check(asked.Count==2 && tab.IsDisposed && view.IsDisposed && field.GetValue(main)==null && tabs.TabPages.Count==1 && !main.MdiChildren.OfType<frmGraphicalModels>().Any() && main.ActiveMdiChild==notes,
                "Yes closes the tab and ends the editor with it");
            command.PerformClick();
            await Wait(()=>Task.FromResult(field.GetValue(main) is GraphicalModelsView next && next!=view && main.ActiveMdiChild==next.Window),"the Graphics command then opens a new tab");
            view=(GraphicalModelsView)field.GetValue(main)!;
            tab=view.Window;
            browser=(WebView2)view.Controls["browser"];
            await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"the new editor's WebView2 is ready");
            await WaitJs("document.querySelector('#stats') && t('#book').length > 0","the new editor's page runs");
            await Expect("q('#title').value==='Untitled diagram' && !t('#stats').includes('5 variables')","no editor was kept behind the closed tab: the new one starts an empty diagram");
            tab.Close();
            Check(asked.Count==2 && tab.IsDisposed && field.GetValue(main)==null,"a tab with no unsaved changes closes without a question");

            // When StatsDirect closes, the diagram is asked about once every document is ready to close.
            main.FormClosing+=closing;
            main.FormClosing+=keep;
            view=await Editor(main,null);
            tab=view.Window;
            main.Close();
            Check(asked.Count==2 && seen.SequenceEqual(new[]{false}) && !main.IsDisposed && !tab.IsDisposed,"closing StatsDirect with no unsaved diagram changes asks nothing");
            await Click("#example");
            await Change("title","Edited title");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical models *"),"an unsaved change in the new editor is marked on its tab");
            notes.Activate();
            answer=false;
            main.Close();
            Check(asked.Count==3 && asked[2]==sentence && seen.Last() && !main.IsDisposed && !tab.IsDisposed,"closing StatsDirect with unsaved diagram changes asks once, and No keeps StatsDirect open");
            Check(main.ActiveMdiChild==tab,"after No the diagram is in front");
            await Expect("q('#title').value==='Edited title'","the unsaved change is still there");
            answer=true;
            main.Close();
            Check(asked.Count==4 && !seen.Last(),"Yes lets StatsDirect close");
            main.Close();
            Check(asked.Count==4 && !seen.Last(),"a close that takes a further step does not ask again");
            await Change("title","Edited again");
            answer=false;
            // The page's message about the change reaches the host through the message loop.
            await Wait(()=>{int before=asked.Count;main.Close();return Task.FromResult(asked.Count==before+1 && seen.Last());},"a further change is asked about again");
            main.FormClosing-=keep;
            main.FormClosing-=closing;

            // A diagram that a workbook holds. Its unsaved changes mark the workbook as changed, and the workbook's own question
            // about saving covers them when StatsDirect closes: the editor does not ask as well. The tab closed by itself asks.
            notes.Close();
            string sample=Sample();
            Check(main.OpenFile(sample,false) && main.ActiveMdiChild is frmSpreadsheetGear,"the study workbook opens");
            var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
            // Where this desktop gives a newly opened workbook the keys at all, a workbook opened with its diagram must have them too.
            bool keysReachWorkbooks=grid.ContainsFocus;
            Console.WriteLine("FOCUS after a workbook with no diagram opens: "+Keys());
            view=await Editor(main,grid);
            tab=view.Window;
            await SaveInside();
            Check(!grid.Dirty && tab.Text=="Graphical models","with the diagram saved in the workbook, neither the workbook nor the tab is marked as changed");
            await Change("title","Second title");
            await Wait(()=>Task.FromResult(grid.Dirty && tab.Text=="Graphical models *"),"a change to the workbook's diagram marks the workbook and the tab as changed");
            int count=asked.Count;
            Check(main.DiagramEditsMayGo() && asked.Count==count,"when StatsDirect closes, the workbook's own question covers the change to its diagram: the editor does not ask as well");
            tab.Close();
            Check(asked.Count==count+1 && !tab.IsDisposed && main.ActiveMdiChild==tab,"the tab closed by itself still asks");
            // File, Save with the tab in front saves the diagram in the workbook, as Save in workbook does.
            await Js("eventsForTest.length=0;");
            Merged("graphicalModelsSave").PerformClick();
            await WaitJs("eventsForTest.some(m=>m.type==='embedded'||m.type==='error')","File, Save with the tab in front reaches the workbook");
            await Expect("eventsForTest.some(m=>m.type==='embedded'&&!m.message) && t('#activity').startsWith('Saved in ') && !t('#subtitle').includes('Unsaved')","it saves the diagram in the workbook and says so");
            await Wait(()=>Task.FromResult(!grid.Dirty && tab.Text=="Graphical models"),"the workbook and the tab are no longer marked as changed");
            Check(Active(FromBook(sample))["title"]!.ToString()=="Second title","the saved file holds the diagram with its change");
            // The workbook's own save takes the diagram's changes with it, as Yes to its closing question does. From that moment
            // they are not asked about, although the page has yet to compare its diagram with the saved one.
            await Change("title","Third title");
            await Wait(()=>Task.FromResult(grid.Dirty && tab.Text=="Graphical models *"),"a further change marks both again");
            count=asked.Count;
            Check(grid.SaveContents(),"the workbook saves, with its diagram");
            Check(main.DiagramEditsMayGo() && view.MayClose(false) && asked.Count==count,"changes that the workbook's save has taken are not asked about, when StatsDirect closes or when the tab closes");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical models" && !grid.Dirty),"the tab loses its mark once the page has compared its diagram with the saved one");
            await Expect("q('#title').value==='Third title' && !t('#subtitle').includes('Unsaved') && errorsForTest.length===0","the page shows the saved diagram, with no unsaved changes");
            tab.Close();
            grid.Close();
            Check(asked.Count==count && tab.IsDisposed && grid.IsDisposed && tabs.TabPages.Count==0 && main.ActiveMdiChild==null,"the clean tab and the saved workbook close without a question");

            // A workbook that holds a diagram opens with the Graphical models tab behind it: the workbook stays in front.
            Check(main.OpenFile(sample,false) && main.ActiveMdiChild is frmSpreadsheetGear,"the workbook with its diagram opens again");
            grid=(frmSpreadsheetGear)main.ActiveMdiChild;
            await Wait(()=>Task.FromResult(field.GetValue(main)!=null),"a workbook that holds a diagram opens the Graphical models tab");
            view=(GraphicalModelsView)field.GetValue(main)!;
            tab=view.Window;
            Check(main.ActiveMdiChild==grid && tabs.TabPages.Count==2 && tabs.TabPages[0]==TabOf(main,grid) && tabs.TabPages[1]==TabOf(main,tab) && tabs.SelectedTab==TabOf(main,grid),
                "the tab is added behind the workbook, which stays in front");
            browser=(WebView2)view.Controls["browser"];
            await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"the editor behind the workbook starts");
            await WaitJs("document.querySelector('#stats') && q('#modelPick')?.value?.length===32 && t('#stats').includes('5 linked') && q('#title').value==='Third title'",
                "it shows the workbook's diagram with its five column links");
            Check(main.ActiveMdiChild==grid && !grid.Dirty,"the workbook is still in front, and unchanged");
            Console.WriteLine("FOCUS after a workbook with a diagram opens: "+Keys());
            Check(!view.ContainsFocus && (grid.ContainsFocus || !keysReachWorkbooks),"the workbook has the keys: neither the editor behind it nor the row of tabs has taken them");
            command.PerformClick();
            await Wait(()=>Task.FromResult(main.ActiveMdiChild==tab && field.GetValue(main)==view),"the Graphics command brings that tab to the front");
            await Picture(main,"tab-workbook-diagram");

            // A page that could not run says what to do, is closed without a question and is replaced at the next use.
            var failed=typeof(GraphicalModelsView).GetMethod("Failed",Members)!;
            await Change("title","Fourth title");
            await Wait(()=>Task.FromResult(tab.Text=="Graphical models *"),"a change is marked before the page fails");
            failed.Invoke(view,null);
            var notice=view.Controls.OfType<Label>().Single();
            Check(view.CouldNotRun && notice.Visible && notice.Text.Contains("Close this tab and choose Graphics, Graphical models again."),"an editor whose page could not run says what to do");
            count=asked.Count;
            var second=main.ShowGraphicalModels();
            Check(second!=view && view.IsDisposed && tab.IsDisposed && asked.Count==count && field.GetValue(main)==second && main.MdiChildren.OfType<frmGraphicalModels>().Single()==second.Window && main.ActiveMdiChild==second.Window,
                "at the next use it is replaced by a new tab, without a question");
            // The closed tab's neighbour, the workbook, was about to come to the front in its place.
            await Task.Delay(300);
            Check(main.ActiveMdiChild==second.Window && tabs.SelectedTab==TabOf(main,second.Window),"and the new tab stays in front");
            browser=(WebView2)second.Controls["browser"];
            await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"the new editor's WebView2 is ready");
            await WaitJs("document.querySelector('#stats') && t('#book').length > 0","the new editor's page runs");
            failed.Invoke(second,null);
            second.Window.Close();
            Check(second.IsDisposed && asked.Count==count && field.GetValue(main)==null && tabs.TabPages.Count==1,"closing a tab whose page could not run asks nothing and ends it");
        }
        finally
        {
            main.FormClosing-=keep;
            main.FormClosing-=closing;
            GraphicalModelsView.Confirm=question;
        }
    }
}

using System.Reflection;
using Microsoft.Web.WebView2.WinForms;
using StatsDirect.UI;
using StatsDirect.UI.HtmlHelp;
using System.Drawing;
using System.Windows.Forms;

internal static partial class Program
{
    // The editor as a tool of the main window: a pane docked beside the workspace that can be popped out, with Help, Pop out and
    // Close in its heading. Close keeps the diagram, so unsaved edits are asked about when StatsDirect itself closes.
    static async Task Pane(frmMain main)
    {
        float scale=main.DeviceDpi/96f;
        int Px(int logical)=>(int)(logical*scale);
        // As wide as the screen allows, up to 1500: every width below is worked out from the size the window really has.
        main.Size=new Size(Px(1500),Px(950));
        var mdi=main.Controls.OfType<MdiClient>().Single();
        int fullWidth=mdi.Width;
        int preferred=Px(Math.Max(main.ClientSize.Width*96/Math.Max(96,main.DeviceDpi)/2,860));
        var view=await Editor(main,null);
        var session=view.Session;
        var panel=session.DockHost.Panel;
        var divider=session.DockHost.Divider;
        var strip=(ToolStrip)view.Controls["heading"];
        ToolStripItem Item(string name)=>strip.Items[name];
        // A tool alone has its own width, between its minimum and what leaves the workspace its room.
        int Alone()
        {
            int available=main.ClientSize.Width-divider.Width;
            return Math.Clamp(preferred,Math.Min(Px(420),available/2),available-Math.Min(Px(240),available/2));
        }

        Check(view.IsDocked && panel.Visible && panel.Dock==DockStyle.Right && view.Parent==panel && session.Window==null && panel.Width==Alone(),
            "the editor is a pane at the right of the main window, at its own width where the window has the room");
        Check(mdi.Width==fullWidth-panel.Width-divider.Width && mdi.Width>=Px(240),"the workspace keeps the rest of the width");
        var shown=strip.Items.Cast<ToolStripItem>().Where(i=>i.Visible).OrderBy(i=>i.Bounds.X).Select(i=>i.Text).ToArray();
        Check(string.Join(" | ",shown)=="Graphical models | Help | Pop out | Close","the heading reads Graphical models, with Help, Pop out and Close at its right");
        Check(Item("help").ToolTipText.Contains("Help page") && Item("close").ToolTipText.Contains("kept") && Item("mode").ToolTipText.Contains("separate window"),
            "each heading button says what it does");

        // The main window's own closing handler, followed by one that keeps the fixture's main window open and records what it saw.
        var asked=new List<string>();
        var seen=new List<bool>();
        bool answer=false;
        var question=GraphicalModelsView.Confirm;
        var closing=(FormClosingEventHandler)typeof(frmMain).GetMethod("frmMain_FormClosing",Members)!.CreateDelegate(typeof(FormClosingEventHandler),main);
        FormClosingEventHandler keep=(_,e)=>{seen.Add(e.Cancel);e.Cancel=true;};
        GraphicalModelsView.Confirm=(_,text)=>{asked.Add(text);return answer;};
        main.FormClosing+=closing;
        main.FormClosing+=keep;
        try
        {
            main.Close();
            Check(asked.Count==0 && seen.SequenceEqual(new[]{false}) && !main.IsDisposed,"closing StatsDirect with no unsaved diagram edits asks nothing");

            await Click("#example");
            await Change("title","Edited title");
            await Wait(()=>Task.FromResult(Item("caption").Text=="Graphical models *"),"an unsaved edit is marked in the pane's heading");

            // Pop out and Dock move the same editor, with its diagram.
            Item("mode").PerformClick();
            await Wait(()=>Task.FromResult(!view.IsDocked && session.Window is {Visible:true} w && w.Owner==main && view.FindForm()==w),
                "Pop out opens the editor in a window of its own that belongs to the main window");
            Check(Item("mode").Text=="Dock" && session.Window.Text=="Graphical models *" && !session.Window.ShowInTaskbar && !panel.Visible && mdi.Width==fullWidth,
                "the workspace takes the full width again and the button reads Dock");
            await Expect("t('#stats').includes('5 variables') && q('#title').value==='Edited title'","the diagram and its unsaved edit moved with the editor");
            session.Window.Close();
            Check(!view.IsShowing && !view.IsDisposed && session.Window==null,"the window's own close button hides the editor and keeps it");
            Check(main.ShowGraphicalModels()==view && view.IsShowing && !view.IsDocked,"shown again, the editor comes back as the window it was");
            Item("mode").PerformClick();
            await Wait(()=>Task.FromResult(view.IsDocked && panel.Visible && view.Parent==panel && session.Window==null && panel.Width==Alone()),
                "Dock returns the editor to its pane at the width it had");
            Check(Item("mode").Text=="Pop out","the button reads Pop out again");
            await Expect("t('#stats').includes('5 variables') && q('#title').value==='Edited title' && errorsForTest.length===0","the diagram is unchanged after Pop out and Dock");

            // Close hides the pane. The question about unsaved edits comes when StatsDirect closes.
            Item("close").PerformClick();
            Check(!view.IsShowing && !view.IsDisposed && !panel.Visible && mdi.Width==fullWidth && asked.Count==0,"Close hides the pane without a question and keeps the diagram");
            main.Close();
            Check(asked.Count==1 && asked[0]=="Discard your unsaved diagram changes and close? Choose No to return to the diagram and save it." && seen.Last() && !main.IsDisposed,
                "closing StatsDirect with unsaved diagram edits asks once, and No keeps StatsDirect open");
            Check(view.IsShowing && view.IsDocked,"after No the diagram is shown again");
            await Expect("q('#title').value==='Edited title'","the unsaved edit is still there");
            answer=true;
            main.Close();
            Check(asked.Count==2 && !seen.Last(),"Yes lets StatsDirect close");
            main.Close();
            Check(asked.Count==2 && !seen.Last(),"a close that takes a further step does not ask again");
            await Change("title","Edited again");
            answer=false;
            // The page's message about the edit reaches the host through the message loop.
            await Wait(()=>{int before=asked.Count;main.Close();return Task.FromResult(asked.Count==before+1 && seen.Last());},"a further edit is asked about again");
        }
        finally
        {
            main.FormClosing-=keep;
            main.FormClosing-=closing;
            GraphicalModelsView.Confirm=question;
        }

        // Help opens the Help page in the Help pane, beside the editor. Side tools share the width and leave the workspace its room.
        var appType=typeof(frmMain).Assembly.GetType("StatsDirect.UI.SdApplication")!;
        var app=appType.GetProperty("SoleInstance",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        var help=(HelpService)appType.GetField("htmlHelp",Members)!.GetValue(app)!;
        Item("help").PerformClick();
        await Wait(()=>Task.FromResult(help.IsDocked && help.View?.Browser.Source?.AbsolutePath.EndsWith("/graphics/graphical_models.htm")==true),
            "the Help button opens the Graphical models page in the Help pane");
        var helpPanel=help.DockHost.Panel;
        void Shared(string label,bool undragged=true)
        {
            int room=main.ClientSize.Width-divider.Width-help.DockHost.Divider.Width,workspace=Math.Min(Px(240),room/2),budget=room-workspace;
            int both=panel.Width+helpPanel.Width;
            bool fits=preferred+Px(460)<=budget,least=Px(420)+Px(240)<budget;
            Console.WriteLine($"SIZES {label}: window {main.ClientSize.Width}, editor {panel.Width}, Help {helpPanel.Width}, workspace {mdi.Width}, scale {scale}");
            Check(view.IsDocked && help.IsDocked && mdi.Width==room-both && both<=budget+2 && panel.Width>0 && helpPanel.Width>0,label+": Help and the editor leave the workspace its room");
            if(undragged) Check(fits ? panel.Width==preferred && helpPanel.Width==Px(460) : both>=budget-2,label+": each has its width where there is room for both, and otherwise they share what there is");
            Check(!least || (panel.Width>=Px(420) && helpPanel.Width>=Px(240)),label+": neither is below its minimum while the minimums fit");
        }
        Shared("as opened");
        foreach(int width in new[]{1800,1100,900,700,1500})
        {
            main.Width=Px(width);
            Shared("window "+width);
        }
        help.Hide();
        Check(view.IsDocked && panel.Width==Alone() && mdi.Width==fullWidth-panel.Width-divider.Width,"with Help closed the editor has its width and the workspace the rest");

        // The edge of a pane can be dragged: the pane takes the width, the workspace has the difference and another pane keeps its
        // own. A pane that is closed neither limits a drag nor is taken for the pane that is dragged, although it still exists.
        var helpDivider=help.DockHost.Divider;
        var showHelp=appType.GetMethod("ShowHelp",Members,[typeof(Form),typeof(string)])!;
        void Drag(Splitter edge,Panel dragged,int width,string label,Panel other=null)
        {
            int before=dragged.Width,space=mdi.Width,kept=other?.Width??0;
            edge.SplitPosition=width;
            Console.WriteLine($"DRAG {label}: {before} -> {dragged.Width} (asked {width}), workspace {space} -> {mdi.Width}");
            Check(dragged.Width==width && mdi.Width==space+before-width && (other?.Width??0)==kept,label);
        }
        // Alone, a pane may be as wide as leaves the workspace its room. Help alone has the width of its own rule: the editor is
        // dragged to that width before it is closed, so that the closed editor's edge stands just where the edge of Help will stand.
        int Most(Splitter edge){int available=main.ClientSize.Width-edge.Width;return available-Math.Min(Px(240),available/2);}
        int helpAvailable=main.ClientSize.Width-helpDivider.Width;
        int helpAlone=Math.Clamp(Px(460),Math.Min(Px(240),helpAvailable/2),Most(helpDivider));
        Drag(divider,panel,Most(divider),"with Help closed, the editor's edge can be dragged out until the workspace has only its room");
        Drag(divider,panel,Math.Max(helpAlone,divider.MinSize),"with Help closed, the editor's edge can be dragged in as if Help were not there");
        Item("close").PerformClick();
        showHelp.Invoke(app,[main,"1407"]);
        await Wait(()=>Task.FromResult(help.IsDocked && !view.IsShowing && helpPanel.Visible),"Help shows alone while the editor is closed");
        Check(helpPanel.Width==helpAlone && mdi.Width==fullWidth-helpPanel.Width-helpDivider.Width,"Help alone has its own width, whatever width the closed editor had");
        Drag(helpDivider,helpPanel,Most(helpDivider),"with the editor closed, the edge of Help can be dragged out until the workspace has only its room");
        Drag(helpDivider,helpPanel,Math.Max(helpAlone-Px(60),helpDivider.MinSize),"with the editor closed, the edge of Help can be dragged in as if the editor were not there");
        Check(main.ShowGraphicalModels()==view && view.IsDocked && help.IsDocked && panel.Visible && helpPanel.Visible,"the editor returns beside Help");
        Shared("after the drags",false);
        Check(helpPanel.Width-Px(40)>=helpDivider.MinSize || panel.Width-Px(40)>=divider.MinSize,"this screen is wide enough for a drag between two panes");
        if(helpPanel.Width-Px(40)>=helpDivider.MinSize) Drag(helpDivider,helpPanel,helpPanel.Width-Px(40),"beside the editor, the edge of Help is dragged and the editor keeps its width",panel);
        else Drag(divider,panel,panel.Width-Px(40),"beside Help, the editor's edge is dragged and Help keeps its width",helpPanel);
        int editorKept=panel.Width,helpKept=helpPanel.Width;
        main.Width-=Px(8);
        main.Width+=Px(8);
        Check(panel.Width==editorKept && helpPanel.Width==helpKept,"after a drag both panes keep their widths when the window is resized");
        help.Hide();
        Check(view.IsDocked && panel.Width==editorKept && mdi.Width==fullWidth-panel.Width-divider.Width,"with Help closed again, the editor keeps the width it had beside Help");

        // A page that could not run is ended by Close, or replaced at the next use.
        var failed=typeof(GraphicalModelsView).GetMethod("Failed",Members)!;
        var field=typeof(frmMain).GetField("graphicalModels",Members)!;
        failed.Invoke(view,null);
        Check(view.CouldNotRun,"the editor knows that its page could not run");
        Item("close").PerformClick();
        Check(view.IsDisposed && field.GetValue(main)==null,"Close ends an editor whose page could not run");
        var second=await Editor(main,null);
        Check(second!=view && second.IsShowing && second.IsDocked,"the next use starts a new editor");
        failed.Invoke(second,null);
        var third=main.ShowGraphicalModels();
        Check(third!=second && second.IsDisposed && third.IsShowing && field.GetValue(main)==third,"an editor whose page could not run is replaced at the next use");
        browser=(WebView2)third.Controls["browser"];
        await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"the new editor's WebView2 is ready");
        await WaitJs("document.querySelector('#stats') && t('#book').length > 0","the new editor's page runs");
        third.Dispose();
        Check(field.GetValue(main)==null && third.Session.DockHost.Panel.IsDisposed,"ending the editor ends its pane");
    }
}

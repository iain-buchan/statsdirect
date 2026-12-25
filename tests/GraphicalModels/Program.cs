using System.Reflection;
using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;
using SpreadsheetGear;
using StatsDirect.UI;
using System.Drawing;
using System.Windows.Forms;

internal static partial class Program
{
    private const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    private static int checks;
    private static int unexpected;
    private static WebView2 browser;
    private static readonly Point Offscreen = new(-20000, -20000);
    private static void Check(bool valid, string label)
    {
        if (!valid) throw new InvalidOperationException(label);
        ++checks;
        Console.WriteLine("PASS " + label);
    }
    private static async Task Wait(Func<Task<bool>> condition, string label)
    {
        var until = DateTime.UtcNow.AddSeconds(18);
        do
        {
            if (await condition()) { Check(true, label); return; }
            await Task.Delay(45);
        } while (DateTime.UtcNow < until);
        throw new TimeoutException(label);
    }

    // Scripts only exercise StatsDirect's own embedded page in this fresh test process.
    private static async Task<string> Js(string source) => await browser.CoreWebView2.ExecuteScriptAsync(
        "(()=>{const q=s=>document.querySelector(s), t=s=>q(s)?.textContent??'', click=s=>q(s).click();" + source + "})()");
    // What the page shows: written when a check of the page fails, as the first thing a reader of a failed run needs.
    private static Task<string> PageNote() => Js("return [t('#activity'),t('#subtitle'),t('#stats'),'workbook '+t('#book'),'reader hidden '+q('#reader')?.hidden,'sheet '+q('#sheet')?.value+' of '+q('#sheet')?.options.length," +
        "'columns '+q('#first')?.value+' to '+q('#last')?.value,'focus on '+(document.activeElement?.id||document.activeElement?.tagName),'page hidden '+document.hidden].join(' | ');");
    private static async Task Expect(string test, string label)
    {
        bool holds = await Js("return !!("+test+");") == "true";
        if (!holds) Console.WriteLine("NOTE the page at the failed check: " + await PageNote());
        Check(holds, label);
    }
    private static async Task WaitJs(string test, string label)
    {
        try { await Wait(async () => await Js("return !!("+test+");")=="true",label); }
        catch (TimeoutException)
        {
            // What the page showed when the wait ran out: the first thing a reader of a failed run needs.
            Console.WriteLine("NOTE the page when the wait ran out: " + await PageNote());
            throw;
        }
    }
    private static async Task Click(string selector)
    {
        if (await Js("click("+JsonSerializer.Serialize(selector)+");return true")!="true")
            throw new Exception("Missing element " + selector);
    }

    [STAThread]
    static int Main(string[] args)
    {
        string mode=args.Length==1?args[0]:"editor";
        // The shared test isolation has already set a scratch profile. Everything this program writes goes beside it.
        Directory.CreateDirectory(scratch);
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(scratch,"webview"));
        if(mode=="validation") return ValidationChecks.Run(fixtures);
        if(mode=="package") return PackageChecks.Run(fixtures);
        if(mode=="report-rules")
        {
            try{ReportRules();Console.WriteLine("PASS "+checks+" Graphical Model Designer checks (report-rules)");return 0;}
            catch(Exception ex){Console.WriteLine("FAIL "+ex);return 1;}
        }
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_,e)=>{unexpected++; Console.WriteLine("UI error "+e.Exception.GetType()+" "+e.Exception.StackTrace);};
        var assembly=typeof(frmMain).Assembly;
        Console.WriteLine("StatsDirect.dll "+Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(assembly.Location)))[..16]);
        Check(assembly.GetManifestResourceNames().Count(n=>n.StartsWith("GraphicalModels."))==4,"four editor resources embedded");
        var license=assembly.GetCustomAttributes().Single(a=>a.GetType().Name=="SpreadsheetGearLicenseAttribute");
        Factory.SetSignedLicense((string)license.GetType().GetProperty("LicenseString")!.GetValue(license)!);
        if(mode=="embedding"){
            CheckEmbeddedModel();
            Console.WriteLine("PASS Graphical Model Designer checks (embedding)");
            return 0;
        }
        var appType=assembly.GetType("StatsDirect.UI.SdApplication")!;
        var app=appType.GetProperty("SoleInstance",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        using var main=new frmMain();
        appType.GetProperty("MainWindow",Members)!.SetValue(app,main);
        foreach(var (evt,method) in new[]{("Load","frmMain_Load"),("Shown","frmMain_Shown"),("FormClosing","frmMain_FormClosing"),("FormClosed","frmMain_FormClosed")})
        {
            var e=typeof(frmMain).GetEvent(evt)!;
            e.RemoveEventHandler(main,typeof(frmMain).GetMethod(method,Members)!.CreateDelegate(e.EventHandlerType!,main));
        }
        HideForTest(main);
        int result=1;
        main.Shown+=async (_,_)=>{
            try
            {
                if(mode=="interop") await Interop(main);
                else if(mode.StartsWith("book-")) await Workbooks(main,mode);
                else if(mode=="editor") await Test(main,Sample());
                else if(mode=="tab") await Tab(main);
                else if(mode=="files") await Files(main);
                else if(mode=="report") await Report(main);
                else if(mode=="links") await Links(main);
                else throw new ArgumentException(mode);
                Check(unexpected==0,"no unhandled exceptions on the UI thread");
                Console.WriteLine("PASS "+checks+" Graphical Model Designer checks ("+mode+")");
                result=0;
            }
            catch(Exception ex){Console.WriteLine("FAIL "+ex);}
            finally
            {
                foreach(var f in main.OwnedForms)f.Dispose();
                foreach(var f in main.MdiChildren)f.Dispose();
                main.Close();
            }
        };
        Application.Run(main);
        return unexpected==0?result:1;
    }

    private static void HideForTest(Form form)
    {
        form.StartPosition=FormStartPosition.Manual;
        form.ShowInTaskbar=false;
        form.Opacity=0;
        form.Bounds=new Rectangle(Offscreen,new Size(1490,950));
    }

    // With a workbook given, the example diagram is linked to its five headings, read as a user reads them.
    private static async Task<GraphicalModelsView> Editor(frmMain main,frmSpreadsheetGear linked)
    {
        // Each scenario starts a new editor. It is a tab of the main window, which stays offscreen,
        // so nothing ever appears in the user's workspace.
        (typeof(frmMain).GetField("graphicalModels",Members)!.GetValue(main) as IDisposable)?.Dispose();
        var front=main.ActiveMdiChild;
        var form=main.ShowGraphicalModels();
        browser=(WebView2)form.Controls["browser"];
        browser.CoreWebView2InitializationCompleted+=(_,a)=>{
            if(!a.IsSuccess){Console.WriteLine("WebView initialization error");return;}
            var c=browser.CoreWebView2;
            c.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess) Console.WriteLine("Navigation error "+e.WebErrorStatus);};
        };
        Check(form.Window.MdiParent==main && main.ActiveMdiChild==form.Window && form.FindForm()==form.Window && main.MdiChildren.OfType<frmGraphicalModels>().Count()==1 &&
            Screen.AllScreens.All(s=>!s.Bounds.IntersectsWith(main.Bounds)), "the editor opens as a tab in front, in the offscreen main window");
        await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"WebView2 ready");
        await WaitJs("document.querySelector('#stats') && t('#book').length > 0", "editor receives workbook context");
        Check(browser.CoreWebView2.Source=="about:blank"&&!browser.CoreWebView2.Settings.AreHostObjectsAllowed, "local document and no host objects");
        await Js("window.eventsForTest=[];window.chrome.webview.addEventListener('message', e=>eventsForTest.push(e.data));window.errorsForTest=[];window.addEventListener('error',e=>errorsForTest.push(e.message));");
        if(linked!=null)
        {
            Check(front==linked,"the workbook to link was in front when the editor opened, and the editor works with it");
            // The example diagram comes as a diagram file whose five variables name the synthetic workbook's headings.
            await OpenFrom("linked-example.json",5);
            await Read(1,"A","E");
        }
        return form;
    }

    // Fixtures are read and never written. Everything a run writes goes to a scratch folder beside the test profile.
    private static readonly string fixtures=FindFixtures();
    private static readonly string scratch=Path.Combine(Environment.GetEnvironmentVariable("STATSDIRECT_USER_DATA_ROOT")!,"graphical-models");
    private static string FindFixtures()
    {
        for(var d=new DirectoryInfo(AppContext.BaseDirectory);d!=null;d=d.Parent)
        {
            string candidate=Path.Combine(d.FullName,"tests","GraphicalModels","fixtures");
            if(Directory.Exists(candidate)) return candidate;
            candidate=Path.Combine(d.FullName,"fixtures");
            if(File.Exists(Path.Combine(candidate,"Coaching study.xlsx"))) return candidate;
        }
        throw new DirectoryNotFoundException("tests/GraphicalModels/fixtures");
    }
    // A scratch copy of the synthetic workbook, so that a fault can never write the fixture.
    private static string Sample()
    {
        string file=Path.Combine(Directory.CreateDirectory(Path.Combine(scratch,"sample-"+Guid.NewGuid().ToString("N"))).FullName,"Coaching study.xlsx");
        File.Copy(Path.Combine(fixtures,"Coaching study.xlsx"),file);
        return file;
    }
    private static string Book(string folder)=>Path.Combine(fixtures,"books",folder,"Coaching study.xlsx");

    private static async Task Read(int row,string first,string last,string expected="headers")
    {
        await Js($"window.eventsForTest=[];q('#row').value={row};q('#first').value='{first}';q('#last').value='{last}';click('#read');");
        await WaitJs($"eventsForTest.some(e=>e.type==='{expected}')", $"read {first}:{last} row {row} gives {expected}");
    }

    private static async Task Test(frmMain main,string sample)
    {
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        var menu=main.MainMenuStrip.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text.Replace("&","")=="Graphics");
        var item=(ToolStripMenuItem)menu.DropDownItems.Find("graphicalModelsMenuItem",false).Single();
        int index=menu.DropDownItems.IndexOf(item);
        Check(item.Text=="&Graphical Model Designer"&&menu.DropDownItems[index-2].Text=="&Forest (Meta-analysis)"&&menu.DropDownItems[index-1].Text=="Funnel (Comp&are Units)"&&menu.DropDownItems[index+1].Text=="&Histogram"&&menu.DropDownItems[index+2].Text=="H&istogram (Text)","menu order and label");
        Check(main.ActiveMdiChild==null&&menu.Enabled&&item.Enabled&&item.Available,"command available without workbook");
        var commands=main.WorksheetCommands();
        Check(commands.Length>100&&!commands.Any(c=>c.Item==item)&&commands.Any(c=>c.Operation=="HistogramPlot"),"graphical editor excluded from automatic worksheet methods");
        var original=File.ReadAllBytes(sample);
        using(var empty=await Editor(main,null))
        {
            await Expect("q('#reader').hidden && q('#tray').children.length===0","no worksheet or headings without a workbook");
            await Click("#example");
            await Expect("t('#stats').includes('5 variables') && t('#stats').includes('0 linked')","standalone example does not link data");
            // The Graphics command with the tab open shows that tab: there is one editor.
            item.PerformClick();
            await Wait(()=>Task.FromResult(main.ShowGraphicalModels()==empty && main.ActiveMdiChild==empty.Window && main.MdiChildren.OfType<frmGraphicalModels>().Count()==1),"the Graphics command shows the one tab again");
            await Expect("t('#stats').includes('5 variables')","the diagram is still there");
            // Open a workbook with the editor already open. The editor must keep its diagram
            // and must not read the new workbook's headings unasked.
            Check(main.OpenFile(sample,false) && main.ActiveMdiChild is frmSpreadsheetGear active && string.Equals(active.Path,sample,StringComparison.OrdinalIgnoreCase),"a workbook opens with the editor open");
            await WaitJs("q('#sheet').value==='Study' && !q('#reader').hidden","startup workbook activation updates existing editor");
            await Expect("q('#tray').children.length===0 && t('#stats').includes('0 linked') && !eventsForTest.some(m=>m.type==='headers')","existing editor does not auto-attach to a newly activated workbook");
        }
        var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
        var view=grid.workbookView;
        Check(menu.Enabled&&item.Enabled,"menu available with worksheet");
        Check(!grid.Dirty,"fresh study workbook clean");
        using(var example=await Editor(main,grid))
        {
            await WaitJs("t('#stats').includes('5 linked')","example linked to the workbook's five headings");
            await Expect("q('#sheet').value==='Study' && q('#row').value==='1' && q('#first').value==='A' && q('#last').value==='E'", "expected range A1:E1");
            await Expect("[...document.querySelectorAll('#tray .name')].map(n=>n.textContent).join('|')==='Prior score|Coaching|Practice|Exam score|Survey reply'", "five exact worksheet headings");
            await Expect("q('#from').value==='D' && q('#to').value==='B' && q('#x').value==='B' && q('#y').value==='D'","example cause and effect selected");
            await Expect("t('#sets').includes('Prior score') && t('#assessment').includes('Sufficient under this DAG')","minimal sufficient adjustment displayed");
            await Click("#edge");
            await Expect("t('#activity').includes('Exam score → Coaching → Practice → Exam score') && t('#stats').includes('6 arrows') && q('#undo').disabled","cycle blocked with exact return route, graph unchanged");
            await Click("#choices input[value=C]");
            await Expect("t('#assessment').includes('Blocks a causal path')","mediator check");
            await Click("#undo");
            await Click("#choices input[value=E]");
            await Expect("t('#assessment').includes('collider')","collider check");
            await Click("#undo");
            await Click("#clear");
            await Expect("t('#assessment').includes('Open non-causal path')","unblocked confounding path");
            await Click("#sets button");
            await Expect("t('#assessment').includes('Sufficient under this DAG')","use proposed set");
            await Expect("errorsForTest.length===0","no page errors from example interaction");
            Check(!grid.Dirty && original.SequenceEqual(File.ReadAllBytes(sample)),"graph edits leave worksheet and source unchanged");

            view.WithLock(()=>view.ActiveWorksheet.Cells["A1"].Value="Changed title");
            await Known("changed same same same same","a changed heading is noticed, and the four other columns are still there");
            await Expect("t('#stats').endsWith('4 linked  ·  1 column not found') && t('[data-node=A]').includes('A not found') && q('#tray').children.length===0","it is said in words, and the heading list is cleared");
            await Expect("eventsForTest.some(m=>m.type==='checked') && !JSON.stringify(eventsForTest.filter(m=>m.type==='checked')).includes('Changed')","the page is not told what the cell says now");
            await Read(1,"A","E");
            await Expect("t('#review').startsWith('The linked column of Prior score (Study!A1) was not found.')&&t('#tray').includes('Changed title')","a renamed heading is not linked again without the user");
        }
        var workbook=(frmSpreadsheetGear)main.CreateGrid("Headings only");
        var w=workbook.workbookView;
        w.WithLock(()=>{
            var s=w.ActiveWorksheet;
            s.Name="Measurement";
            s.Cells["A1"].Value="Repeat";
            s.Cells["B1"].Value="Repeat";
            s.Cells["D1"].Value="SUPPRESSED_COLUMN";
            s.Cells["D1"].EntireColumn.Hidden=true;
            s.Cells["E1"].Formula="=B2";
            s.Cells["F1:G1"].MergeCells=true;
            s.Cells["F1"].Value="SUPPRESSED_MERGE";
            s.Cells["H1"].Value=new string('h',513);
            s.Cells["I1"].Value=new string('i',201);
            s.Cells["J1"].Value="Δ score (±) <study> & %";
            s.Cells["A2"].Value="SUPPRESSED_OBSERVATION";
            s.Cells["B2"].Value="SUPPRESSED_FORMULA";
            s.Cells["A3"].Value="SUPPRESSED_ROW";
            s.Cells["A3"].EntireRow.Hidden=true;
            s.Cells["A4"].Value="Alternative heading";
            s.Cells["A5"].Value=12.375;
            s.Cells["B5"].Value=true;
            s.Cells["C5"].NumberFormat="@";
            s.Cells["C5"].Value="12,375";
            s.Cells["E5"].Value=new string('q',159)+"🔬"+new string('z',351);
            var other=w.ActiveWorkbook.Worksheets.Add();
            other.Name="SUPPRESSED_SHEET";
            w.ActiveWorksheet=s;
            other.Visible=SheetVisibility.Hidden;
            w.RangeSelection=s.Cells["A1:J2"];
        });
        using(var ordinary=await Editor(main,null))
        {
            await Expect("t('#book').length && q('#reader').hidden===false && q('#sheet').options.length===1 && q('#sheet').value==='Measurement' && q('#first').value==='A' && q('#last').value==='J'","visible sheet and selected column bounds");
            await Expect("q('#tray').children.length===0 && !t('#book').includes('SUPPRESSED_')","a tab opened without the Graphics command reads no headings");
            // The Graphics command lists the headings of the columns that are selected in the worksheet: row 1 of those columns, or
            // the selected cells themselves when they lie in one row. Nothing else is read, and nothing is added to the diagram.
            async Task Command(string selection)
            {
                if(selection!=null) w.WithLock(()=>w.RangeSelection=w.ActiveWorksheet.Cells[selection]);
                await Js("window.eventsForTest=[];");
                item.PerformClick();
                await Task.Yield();   // the command runs from the message queue; the marker follows whatever it sent to the page
                ordinary.Command("marker");
                await WaitJs("eventsForTest.some(m=>m.type==='command'&&m.name==='marker')","the Graphics command was carried out"+(selection==null?"":" with "+selection+" selected"));
            }
            const string listed="eventsForTest.filter(m=>m.type==='headers')";
            await Command(null);
            await Expect(listed+".length===1 && "+listed+"[0].preloaded===true && eventsForTest.findIndex(m=>m.type==='context')<eventsForTest.findIndex(m=>m.type==='headers') && "+listed+"[0].headers.map(h=>h.column).join(',')==='A,B,C,I,J' && "+listed+"[0].skipped===5 && "+listed+"[0].row===1",
                "the Graphics command lists the headings of the selected columns A to J, without the hidden, formula, merged and oversize ones");
            await Expect("!JSON.stringify(eventsForTest).includes('SUPPRESSED_')","the listing sends no observation and no hidden or formula value");
            await Expect("q('#tray').children.length===5 && q('#row').value==='1' && t('#scope')==='5 columns from your worksheet selection · 5 skipped · Only row 1' && t('#activity').startsWith('The columns you selected are listed under Column headings.') && t('#stats').includes('0 variables')",
                "the page shows them under Column headings and says so, and adds nothing to the diagram");
            await Command("B2");
            await Expect("!eventsForTest.some(m=>m.type==='context'||m.type==='headers'||m.type==='stale') && q('#tray').children.length===5","chosen again with one cell selected, the command changes nothing: the list stays");
            await Command("M1:N5");
            await Expect("!eventsForTest.some(m=>m.type==='context'||m.type==='headers') && q('#tray').children.length===5","columns outside the used part of the sheet list nothing");
            await Command("A3:B3");
            await Expect("!eventsForTest.some(m=>m.type==='headers') && !JSON.stringify(eventsForTest).includes('SUPPRESSED_ROW')","a selection in a hidden row lists nothing");
            await Command("B3,A:A,I:J");
            await Expect(listed+".length===1 && "+listed+"[0].headers.map(h=>h.column).join(',')==='A,I,J' && "+listed+"[0].row===1 && "+listed+"[0].skipped===0 && q('#first').value==='A' && q('#last').value==='A'",
                "columns added with Ctrl to the cursor's cell are listed without that cell's column");
            await Command("A4:B4");
            await Expect(listed+".length===1 && "+listed+"[0].row===4 && "+listed+"[0].headers.map(h=>h.column+'='+h.heading).join(',')==='A=Alternative heading,B=' && q('#row').value==='4' && t('#scope')==='2 columns from your worksheet selection · Only row 4'",
                "a selection within one row lists those cells as the headings");
            w.WithLock(()=>w.RangeSelection=w.ActiveWorksheet.Cells["A1:B2"]);
            await Js("window.eventsForTest=[];");
            await Click("#refresh");
            await WaitJs(listed+".length===1 && !q('#refresh').disabled","Refresh takes the worksheet selection again");
            await Expect(listed+"[0].preloaded===true && "+listed+"[0].headers.map(h=>h.column).join(',')==='A,B' && q('#tray').children.length===2 && q('#first').value==='A' && q('#last').value==='B'","Refresh lists the two selected columns");
            w.WithLock(()=>w.RangeSelection=w.ActiveWorksheet.Cells["A1:J2"]);
            await Read(1,"A","J");
            await Expect("eventsForTest.at(-1).headers.map(h=>h.column).join(',')==='A,B,C,I,J' && eventsForTest.at(-1).skipped===5","skipped hidden, formula, merged and oversize cells");
            await Expect("!JSON.stringify(eventsForTest).includes('SUPPRESSED_')","no adjacent, hidden or formula-derived values in messages");
            await Expect("eventsForTest.at(-1).headers.map(h=>h.heading).join('|')==='Repeat|Repeat||'+'i'.repeat(201)+'|Δ score (±) <study> & %'","duplicates, blank, long and Unicode headings intact");
            await Expect("[...document.querySelectorAll('#tray .name')][2].textContent==='Column C' && t('#tray').includes('<study>') && !q('#tray study')","blank fallback and literal special characters");
            await Click("#tray button");
            await Expect("t('#stats').includes('1 linked')","add heading as a linked variable");
            await Click("#addall");
            await Expect("t('#stats').includes('5 linked') && q('#addall').hidden","add remaining visible headings once");
            await Expect("t('#x').includes('Measurement!A1') && t('#x').includes('Measurement!B1')","duplicate labels distinguished by source column");
            await Read(0,"A","J");
            await Expect("eventsForTest.at(-1).headers.length===9 && eventsForTest.at(-1).headers.every(h=>h.heading==='')","row zero uses letters only and excludes hidden columns");
            await Read(3,"A","A","error");
            await Expect("!JSON.stringify(eventsForTest).includes('SUPPRESSED_ROW')","hidden row refused before heading transmission");
            await Read(4,"A","A");
            await Expect("eventsForTest.at(-1).headers[0].heading==='Alternative heading'","explicit non-first heading row");
            var culture=System.Globalization.CultureInfo.CurrentCulture;
            try {
                System.Globalization.CultureInfo.CurrentCulture=System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
                var portable=w.WithLock(()=>GraphicalHeadings.Read(w.ActiveWorksheet,5,"A","E",out _));
                Check(portable[0].heading is double d && d==12.375,"French locale preserves numeric headings");
                Check(Equals(portable[1].heading,"TRUE") && Equals(portable[2].heading,"12,375"),"Boolean and literal text headings preserved");
                await Read(5,"A","E");
                await Expect("[...document.querySelectorAll('#tray .name')].map(n=>n.textContent).join('|')==='12.375|TRUE|12,375|'+'q'.repeat(159)+'🔬'+'z'.repeat(351)","decimal, Boolean and Unicode headings arrive intact in WebView2");
            }finally{System.Globalization.CultureInfo.CurrentCulture=culture;}
            await Read(1,"C","A","error");
            await Read(1,"A","IW","error");
            await Read(1,"XFE","XFE","error");
            await Read(0,"XFD","XFD");
            await Expect("eventsForTest.at(-1).headers[0].column==='XFD'","last worksheet column");
            await Read(0,"A","IV");
            await Expect("eventsForTest.at(-1).headers.length===255 && eventsForTest.at(-1).skipped===1","256-column boundary, excluding hidden column");
            await Js("window.oldRequest=eventsForTest.at(-1);");
            grid.Activate();
            await WaitJs("q('#sheet').value==='Study' && q('#tray').children.length===0","workbook switch drops previous range");
            await Known("same same same same same","the links to the workbook that is not in front any more are compared with that workbook");
            await Js("window.eventsForTest=[];window.chrome.webview.postMessage({...oldRequest,type:'headers'});");
            await WaitJs("eventsForTest.some(e=>e.type==='error')","stale read request rejected");
            await Expect("!eventsForTest.some(e=>e.type==='headers')","stale request returns no headings");
            await Expect("errorsForTest.length===0","no page errors from workbook tests");
        }
        // A selection wider than the editor reads at once: the first 256 of its columns, and the page is told that there were more.
        var wide=(frmSpreadsheetGear)main.CreateGrid("Wide");
        var ww=wide.workbookView;
        var many=ww.WithLock(()=>{
            var s=ww.ActiveWorksheet;
            s.Cells[0,0].Value="First";
            s.Cells[0,299].Value="Last";
            ww.RangeSelection=s.Cells[0,0,1,299];
            return GraphicalHeadings.ReadSelected(wide);
        });
        Check(many is {Limited:true,Row:1,Skipped:0} && many.Headings.Length==256 && many.Headings[0].column=="A" && Equals(many.Headings[0].heading,"First") && many.Headings[255].column=="IV",
            "a selection of 300 columns lists its first 256 and says that there were more");
        var none=ww.WithLock(()=>{ww.RangeSelection=ww.ActiveWorksheet.Cells["C7"];return GraphicalHeadings.ReadSelected(wide);});
        Check(none==null,"one cell alone lists nothing");
        Check(original.SequenceEqual(File.ReadAllBytes(sample)),"all test workbook edits confined to memory");
    }
}

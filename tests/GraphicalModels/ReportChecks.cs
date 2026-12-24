using System.IO.Compression;
using System.Net;
using Microsoft.Web.WebView2.WinForms;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using StatsDirect.UI;
using System.Windows.Forms;

internal static partial class Program
{
    private const string NotAPicture="The diagram did not produce a picture that a report can take.";
    private const string Unreadable="The diagram's details could not be read. Refresh the diagram and try again.";

    private static bool Refused(Func<string> build,string message)
    {
        try{build();return false;}
        catch(InvalidDataException ex){return ex.Message==message;}
    }

    // The report item is built from what the editor's page sends. Nothing but the editor's own drawing passes as its picture,
    // and every word is written as text.
    static void ReportRules()
    {
        const string ns="http://www.w3.org/2000/svg";
        string Svg(string inner,string box="viewBox=\"0 0 200 100\" width=\"200\" height=\"100\"")=>$"<svg xmlns=\"{ns}\" {box}>{inner}</svg>";
        string drawing="<title>A &amp; B</title><rect x=\"0\" y=\"0\" width=\"200\" height=\"100\" fill=\"white\"/>"+
            "<defs><marker id=\"tip-regular\" markerWidth=\"10\" markerHeight=\"10\" markerUnits=\"userSpaceOnUse\" refX=\"9\" refY=\"5\" orient=\"auto\"><path d=\"M0 0 L10 5 L0 10 L2 5 Z\" fill=\"#58728a\"/></marker></defs>"+
            "<g transform=\"translate(24 24)\"><g><path d=\"M0 0 L50 50\" fill=\"none\" stroke=\"#58728a\" stroke-width=\"2\" marker-end=\"url(#tip-regular)\" stroke-dasharray=\"none\" class=\"shaft\"/></g>"+
            "<g transform=\"translate(60 60)\"><title>Age: years</title><rect class=\"outline\" x=\"-80\" y=\"-31\" width=\"160\" height=\"62\" rx=\"10\" stroke=\"#476580\" stroke-width=\"1.6\" stroke-dasharray=\"6 4\" fill=\"#ffffff\" fill-opacity=\"0.82\"/>"+
            "<text x=\"0\" y=\"-3\" text-anchor=\"middle\" font-size=\"15\" font-family=\"Segoe UI, sans-serif\" fill=\"#183550\" font-weight=\"600\">Age: years &lt;b&gt;</text></g></g>";
        string good=Svg(drawing);
        string taken=GraphicalReport.Picture(good);
        Check(taken.StartsWith("<svg ") && taken.Contains("marker-end=\"url(#tip-regular)\"") && taken.Contains("Age: years &lt;b&gt;") && taken.Contains("<title>Age: years</title>") && !taken.Contains("class="),
            "the editor's own drawing passes: text stays text, the arrowhead keeps its reference, the page's classes are dropped");
        var pictures=new (string what,string svg)[]
        {
            ("a script",Svg("<script>alert(1)</script>")),
            ("a foreign object",Svg("<foreignObject><p xmlns=\"http://www.w3.org/1999/xhtml\">x</p></foreignObject>")),
            ("an image",Svg("<image href=\"https://example.invalid/a.png\"/>")),
            ("a link",Svg("<a href=\"https://example.invalid/\"><rect/></a>")),
            ("a reused element",Svg("<use href=\"#tip\"/>")),
            ("a style sheet",Svg("<style>rect{fill:red}</style>")),
            ("an animation",Svg("<rect><animate attributeName=\"x\" to=\"5\"/></rect>")),
            ("an event attribute",Svg("<rect onclick=\"alert(1)\"/>")),
            ("a style attribute",Svg("<rect style=\"fill:red\"/>")),
            ("an outside reference in a fill",Svg("<rect fill=\"url(https://example.invalid/p)\"/>")),
            ("an arrowhead from outside the picture",Svg("<path d=\"M0 0\" marker-end=\"url(https://example.invalid/m#a)\"/>")),
            ("an attribute of another namespace","<svg xmlns=\""+ns+"\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" viewBox=\"0 0 200 100\" width=\"200\" height=\"100\"><rect xlink:href=\"#a\"/></svg>"),
            ("a comment",Svg("<!-- note -->")),
            ("a processing instruction",Svg("<?note x?>")),
            ("a character data section",Svg("<text><![CDATA[x]]></text>")),
            ("a document type","<!DOCTYPE svg [<!ENTITY e \"x\">]>"+Svg("<text>&e;</text>")),
            ("no namespace","<svg viewBox=\"0 0 200 100\" width=\"200\" height=\"100\"><rect/></svg>"),
            ("a page of another kind","<div xmlns=\"http://www.w3.org/1999/xhtml\">x</div>"),
            ("no size",Svg("<rect/>","viewBox=\"0 0 200 100\"")),
            ("a corner away from 0 0",Svg("<rect/>","viewBox=\"-10 -10 200 100\" width=\"200\" height=\"100\"")),
            ("a size that differs from its box",Svg("<rect/>","viewBox=\"0 0 200 100\" width=\"100%\" height=\"100\"")),
            ("an empty box",Svg("<rect/>","viewBox=\"0 0 0 0\" width=\"0\" height=\"0\"")),
            ("two pictures",Svg("<rect/>")+Svg("<rect/>")),
            ("nothing",""),
            ("a broken picture","<svg xmlns=\""+ns+"\""),
            ("a picture over 4 MB",Svg("<text>"+new string('a',4*1024*1024)+"</text>")),
        };
        foreach(var (what,svg) in pictures)Check(Refused(()=>GraphicalReport.Picture(svg),NotAPicture),"refused as a picture: "+what);

        object Variable(string name,string role,string column="",string heading="",string workbook="",bool review=false)=>new{name,role,column,heading,workbook,review};
        // a name with what a report's sanitizer acts on
        const string awkward="a --> b ]]> </title><b>&amp; url(http://invalid.example/x) \"q\" 'r' \u2013 Gr\u00F6\u00DFe";
        JsonObject model=JsonNode.Parse(File.ReadAllText(Exchanged("linked-example.json")))!.AsObject();
        model["nodes"]![0]!["label"]=awkward;
        var item=new{type="report",title="Coaching <b> & scores",diagram=model.ToJsonString(new JsonSerializerOptions{WriteIndented=true}),svg=good,exposure="Coaching",outcome="Exam score",
            sets=new[]{new[]{"Prior score"},new[]{"Motivation","Age: years"},Array.Empty<string>()},
            own=new{names=new[]{"Prior score"},title="Sufficient under this DAG",why="All non-causal paths are blocked for this total effect."},
            unmeasured=new[]{"Motivation"},notes=new[]{"Under the arrows and measurement assumptions shown."},
            variables=new[]{Variable("Coaching","Exposure","Study!B1","Coaching","Coaching study.xlsx"),Variable("Exam score","Outcome","Study!D1","Exam <score>","Coaching study.xlsx",true),
                Variable("Motivation","Unmeasured"),Variable("Prior score","Adjusted","Study!C1","Prior score","Coaching study.xlsx"),Variable("Age: years","Measured")}};
        JsonObject Fresh()=>JsonSerializer.SerializeToNode(item)!.AsObject();
        string Html(JsonObject o)=>GraphicalReport.Html(JsonSerializer.SerializeToElement(o));
        string html=Html(Fresh());
        Check(html.StartsWith("<h2>Graphical model</h2><p><strong>Coaching &lt;b&gt; &amp; scores</strong></p><svg ") && !html.Contains("<b>"),"the item starts with its heading, the diagram's name as text, and the picture");
        string carried=WebUtility.HtmlDecode(Regex.Match(html,"<svg [^>]* data-statsdirect-diagram=\"([^\"]*)\"").Groups[1].Value);
        Check(carried.Length>0 && Regex.Matches(html,"data-statsdirect-diagram").Count==1 && JsonNode.DeepEquals(JsonNode.Parse(carried),model),"the picture carries the diagram, the same as a diagram file holds it");
        Check(carried.All(c=>c is >=' ' and <='~') && carried.IndexOfAny("<>&'(".ToCharArray())<0,"on one line of plain ASCII, without the characters that a sanitizer acts on");
        Check(GraphicalReport.Carried(carried)==carried,"what a picture carries reads and writes back as it was");
        var unnamed=Fresh();unnamed["title"]="Untitled diagram";
        Check(Html(unnamed).StartsWith("<h2>Graphical model</h2><svg "),"a diagram that has no name of its own goes in under the heading alone");
        Check(html.Contains("<p>Exposure: <strong>Coaching</strong><br>Outcome: <strong>Exam score</strong></p>"),"the exposure and the outcome are named");
        Check(html.Contains("<p>Minimal adjustment sets for the total effect:<br>Prior score<br>Motivation + Age: years<br>No adjustment needed</p>"),"each minimal adjustment set has a line");
        Check(html.Contains("<p>Adjusted for in this diagram: <strong>Prior score</strong><br>Sufficient under this DAG. All non-causal paths are blocked for this total effect.</p>"),"the user's own adjustment set is stated with its finding");
        Check(html.Contains("<p>Unmeasured variables: Motivation</p>") && html.Contains("<p>Under the arrows and measurement assumptions shown.</p>"),"unmeasured variables and the notes follow");
        Check(html.Contains("<table><tr><th>Variable</th><th>Role</th><th>Worksheet column</th><th>Column heading</th></tr><tr><td>Coaching</td><td>Exposure</td><td>Study!B1</td><td>Coaching</td></tr>") &&
            html.Contains("<tr><td>Exam score</td><td>Outcome</td><td>Study!D1 (not found)</td><td>Exam &lt;score&gt;</td></tr>") &&
            html.Contains("<tr><td>Motivation</td><td>Unmeasured</td><td>Not linked</td><td></td></tr>") &&
            html.EndsWith("</table><p>The worksheet columns are in Coaching study.xlsx.</p>"),"the variables are listed with role, worksheet column and heading, and the workbook is named once");

        var unlinked=Fresh();
        foreach(var v in unlinked["variables"]!.AsArray()){v!["column"]="";v["heading"]="";v["workbook"]="";v["review"]=false;}
        unlinked["own"]=null;unlinked["exposure"]="";unlinked["outcome"]="";unlinked["sets"]=new JsonArray();
        html=Html(unlinked);
        Check(html.Contains("<table><tr><th>Variable</th><th>Role</th></tr><tr><td>Coaching</td><td>Exposure</td></tr>") && html.EndsWith("</table>") &&
            !html.Contains("Worksheet") && !html.Contains("Exposure:") && !html.Contains("Minimal adjustment") && !html.Contains("Adjusted for in this diagram"),
            "a diagram with no links, no exposure and outcome, and no adjustment set of its own is reported without those parts");
        var two=Fresh();
        two["variables"]![3]!["workbook"]="Second <book>.xlsx";
        html=Html(two);
        Check(html.Contains("<td>Coaching study.xlsx \u00B7 Study!B1</td>") && html.Contains("<td>Second &lt;book&gt;.xlsx \u00B7 Study!C1</td>") && !html.Contains("The worksheet columns are in"),
            "links to more than one workbook name the workbook on each line");

        var broken=new (string what,Action<JsonObject> change,string message)[]
        {
            ("no variables",o=>o["variables"]=new JsonArray(),Unreadable),
            ("81 variables",o=>{var a=new JsonArray();for(int i=0;i<81;i++)a.Add(JsonSerializer.SerializeToNode(Variable("V"+i,"Measured")));o["variables"]=a;},Unreadable),
            ("a role of another kind",o=>o["variables"]![0]!["role"]="Confounder",Unreadable),
            ("a column without its workbook",o=>o["variables"]![0]!["workbook"]="",Unreadable),
            ("a variable with no name",o=>o["variables"]![0]!["name"]="",Unreadable),
            ("13 adjustment sets",o=>{var a=new JsonArray();for(int i=0;i<13;i++)a.Add(new JsonArray("A"));o["sets"]=a;},Unreadable),
            ("a name of 101 characters for the diagram",o=>o["title"]=new string('t',101),Unreadable),
            ("an adjustment set of its own with no names",o=>o["own"]!["names"]=new JsonArray(),Unreadable),
            ("a missing part",o=>o.Remove("notes"),Unreadable),
            ("a picture that is not text",o=>o["svg"]=5,Unreadable),
            ("no diagram for the picture to carry",o=>o.Remove("diagram"),Unreadable),
            ("a diagram that is not text",o=>o["diagram"]=5,Unreadable),
            ("a diagram that is not JSON",o=>o["diagram"]="{",Unreadable),
            ("a diagram of another format",o=>o["diagram"]=o["diagram"]!.GetValue<string>().Replace("StatsDirect-DAG","Another-DAG"),Unreadable),
            ("a diagram with a property given twice",o=>o["diagram"]="{\"format\":\"StatsDirect-DAG\",\"format\":\"StatsDirect-DAG\"}",Unreadable),
            ("a diagram whose arrows form a loop",o=>{var d=JsonNode.Parse(o["diagram"]!.GetValue<string>())!;string A(int i)=>d["nodes"]![i]!["id"]!.GetValue<string>();
                d["edges"]=new JsonArray(new JsonArray(A(0),A(1)),new JsonArray(A(1),A(0)));o["diagram"]=d.ToJsonString();},Unreadable),
            ("a name that is not text",o=>o["variables"]![0]!["name"]=5,Unreadable),
            ("a picture with a script",o=>o["svg"]=Svg("<script>alert(1)</script>"),NotAPicture),
        };
        foreach(var (what,change,message) in broken)
        {
            var o=Fresh();
            change(o);
            Check(Refused(()=>Html(o),message),"refused as a report item: "+what);
        }
    }

    private static async Task<string> ReportJs(frmReportWebView report,string source)=>
        await report.LearningReport.Browser.CoreWebView2.ExecuteScriptAsync("(()=>{"+source+"})()");
    private static Task WaitReport(frmReportWebView report,string test,string label)=>Wait(async()=>await ReportJs(report,"return !!("+test+");")=="true",label);
    private static async Task Answered(string label)
    {
        await WaitJs("eventsForTest.some(m=>m.type==='reported'||m.type==='reportFailed'||m.type==='error')",label);
        Console.WriteLine("Editor feedback "+await Js("return t('#activity');"));
    }

    // Add to report, from the editor's button to the report's page and its saved files.
    static async Task Report(frmMain main)
    {
        ReportRules();
        typeof(frmMain).GetMethod("AddTemplates",Members)!.Invoke(main,null);
        string file=Sample();
        Check(main.OpenFile(file,false) && main.ActiveMdiChild is frmSpreadsheetGear,"the study workbook opens");
        var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
        using var view=await Editor(main,grid);
        await Expect("t('#report')==='Add to report' && !q('#report').disabled && q('#report').classList.contains('primary') && !q('#report').nextElementSibling && !q('#embed')","Add to report is the main button, last in the toolbar and ready for a diagram with variables");
        Check(!main.MdiChildren.OfType<frmReportWebView>().Any(),"no report is open before the first use");
        // What the page sends is recorded on its way to the host: the page's own functions are not reachable from outside it.
        await Js("window.sentForTest=[];const w=window.chrome.webview,send=w.postMessage.bind(w);w.postMessage=m=>{sentForTest.push(m);send(m)};eventsForTest.length=0;");
        await Click("#report");
        await Answered("the host answered Add to report");
        using var sent=JsonDocument.Parse(JsonSerializer.Deserialize<string>(await Js("return JSON.stringify(sentForTest.find(m=>m.type==='report')??{});"))!);
        var item=sent.RootElement;
        Check(item.TryGetProperty("svg",out _),"the page sent the diagram as a report item");
        string title=item.GetProperty("title").GetString(),exposure=item.GetProperty("exposure").GetString(),outcome=item.GetProperty("outcome").GetString();
        Check(title.Length>0 && exposure.Length>0 && outcome.Length>0 && item.GetProperty("sets").GetArrayLength()>0 && item.GetProperty("own").ValueKind==JsonValueKind.Object &&
            item.GetProperty("variables").GetArrayLength()==5 && item.GetProperty("variables").EnumerateArray().All(v=>v.GetProperty("column").GetString().StartsWith("Study!")),
            "the example diagram has an exposure, an outcome, adjustment sets, an adjustment set of its own and five linked variables");
        string own=await Js("return t('#assessment');");
        Check(own.Contains(item.GetProperty("own").GetProperty("title").GetString()),"the item states the finding that the Total effect tab shows");
        var report=main.MdiChildren.OfType<frmReportWebView>().Single();
        await Expect("eventsForTest.some(m=>m.type==='reported') && t('#activity')==="+JsonSerializer.Serialize("Added to "+report.Text+". Double-click the diagram there to edit it.")+" && q('#activity').dataset.tone==='' && !q('#report').disabled",
            "the editor says which report took the diagram, and the button is ready again");
        Check(main.ActiveMdiChild==report && report.Dirty,"the report comes to the front, marked as changed");
        Check(Tabs(main).SelectedTab==TabOf(main,report) && Tabs(main).SelectedTab.Text==report.Text,"the report's tab is the one selected: the user sees the report with the diagram added to it");
        // Back on the Graphical Model Designer tab the diagram is as it was, still with the workbook that was last in front.
        view.Window.Activate();
        Check(main.ActiveMdiChild==view.Window && Tabs(main).SelectedTab==TabOf(main,view.Window),"the Graphical Model Designer tab comes back to the front");
        await Expect("t('#stats').includes('5 variables') && t('#stats').includes('5 linked') && t('#book')==='Coaching study.xlsx' && !q('#report').disabled && errorsForTest.length===0",
            "there the diagram is as it was, with its links to the workbook that was last in front");
        report.Activate();
        Check(main.ActiveMdiChild==report,"the report is in front again for the checks of what it holds");
        await WaitReport(report,"document.querySelectorAll('.report-entry').length===1 && !!document.querySelector('.report-entry .report-media svg')","the report holds the item, with its picture sized like a report picture");
        string text=JsonSerializer.Deserialize<string>(await ReportJs(report,"return document.querySelector('.report-entry').innerText;"))!;
        Check(text.Contains("Graphical model") && text.Contains(title) && text.Contains("Exposure: "+exposure) && text.Contains("Outcome: "+outcome),"the item names the diagram, its exposure and its outcome");
        Check(item.GetProperty("sets").EnumerateArray().All(set=>text.Contains(set.GetArrayLength()==0?"No adjustment needed":string.Join(" + ",set.EnumerateArray().Select(n=>n.GetString())))),
            "each minimal adjustment set is in the item");
        Check(text.Contains("Adjusted for in this diagram: "+string.Join(" + ",item.GetProperty("own").GetProperty("names").EnumerateArray().Select(n=>n.GetString()))) &&
            text.Contains(item.GetProperty("own").GetProperty("title").GetString()),"the adjustment set ticked in the editor is in the item with its finding");
        Check(item.GetProperty("variables").EnumerateArray().All(v=>text.Contains(v.GetProperty("name").GetString()) && text.Contains(v.GetProperty("column").GetString())) &&
            text.Contains("The worksheet columns are in Coaching study.xlsx."),"each variable is listed with its worksheet column, and the workbook is named");
        await WaitReport(report,"(()=>{const s=document.querySelector('.report-entry svg');const ends=[...s.querySelectorAll('[marker-end]')];"+
            "return /^0 0 \\d+ \\d+$/.test(s.getAttribute('viewBox')) && s.getBoundingClientRect().width>100 && s.querySelectorAll('text').length>=10 && ends.length>=1 && "+
            "ends.every(p=>s.querySelector('#'+CSS.escape(p.getAttribute('marker-end').slice(5,-1)))) && !s.querySelector('script,foreignObject,image,a,use,style')})()",
            "the picture is drawn in the report with its labels and its arrowheads");
        var read=await report.LearningReport.CallAsync("analysisResults",new{offset=0,includeResultIds=false,latestOnly=false});
        Check(read.GetProperty("total").GetInt32()==0 && read.GetProperty("results").GetArrayLength()==0,"the item is a picture with notes, not an analysis: the results that AI Assist reads do not include it");

        // The editor keeps its worksheet while the report is in front.
        await Expect("t('#stats').includes('5 linked') && !q('#reader').hidden && q('#sheet').value==='Study' && !eventsForTest.some(m=>m.type==='stale')",
            "with the report in front, the editor keeps its worksheet and its five checked links");
        Check(!grid.Dirty,"adding the diagram to a report leaves the workbook unchanged");

        await Js("eventsForTest.length=0;");
        await Click("#report");
        await Answered("the host answered the second Add to report");
        await Expect("eventsForTest.some(m=>m.type==='reported')","a second item is added");
        Check(main.MdiChildren.OfType<frmReportWebView>().Single()==report,"it goes to the same report");
        await WaitReport(report,"document.querySelectorAll('.report-entry').length===2","the report holds two items");
        await WaitReport(report,"(()=>{const ids=[...document.querySelectorAll('.report-entry marker')].map(m=>m.id);"+
            "return ids.length>=2 && new Set(ids).size===ids.length && [...document.querySelectorAll('.report-entry')].every(e=>{const s=e.querySelector('svg');"+
            "return [...s.querySelectorAll('[marker-end]')].every(p=>s.querySelector('#'+CSS.escape(p.getAttribute('marker-end').slice(5,-1))))})})()",
            "two diagrams in one report keep their own arrowheads");

        // Iain's wish of 23 and 24 December 2026: a diagram in a report opens in the designer again, by a double-click or by Edit diagram.
        await EditFromReport(main,view,report,item.GetProperty("diagram").GetString(),title);

        // A refusal is said plainly in the editor, adds nothing, and leaves the button ready.
        await Js("eventsForTest.length=0;window.chrome.webview.postMessage({type:'report',title:'x'});");
        await Answered("an item that cannot be read is answered");
        await Expect("eventsForTest.some(m=>m.type==='reportFailed') && t('#activity')==="+JsonSerializer.Serialize(Unreadable)+" && q('#activity').dataset.tone==='error' && !q('#report').disabled",
            "a refused Add to report is said plainly, and the button is ready again");
        await Js("eventsForTest.length=0;const item={...sentForTest.find(m=>m.type==='report')};item.svg=item.svg.replace('</svg>','<script>1</script></svg>');window.chrome.webview.postMessage(item);");
        await Answered("a picture that carries more than the drawing is answered");
        await Expect("eventsForTest.some(m=>m.type==='reportFailed'&&m.message==="+JsonSerializer.Serialize(NotAPicture)+")","a picture that carries more than the drawing is refused");
        await WaitReport(report,"document.querySelectorAll('.report-entry').length===2 && !document.querySelector('.report-entry script')","the refused items added nothing to the report");
        await Expect("t('#stats').includes('5 linked') && errorsForTest.length===0","the editor is unchanged by the refusals");

        // The report's own saving takes the item: Word, HTML and PDF.
        string output=Directory.CreateDirectory(Path.Combine(scratch,"report-"+Guid.NewGuid().ToString("N"))).FullName;
        var page=report.LearningReport;
        await page.SaveAsync(Path.Combine(output,"diagram.docx"),"Diagram","docx");
        using(var zip=ZipFile.OpenRead(Path.Combine(output,"diagram.docx")))
        {
            using var reader=new StreamReader(zip.GetEntry("word/document.xml")!.Open());
            string xml=await reader.ReadToEndAsync();
            Check(xml.Contains("Graphical model") && xml.Contains(exposure) && xml.Contains(outcome) && xml.Contains("w:tbl"),"the Word file holds the item's words and its table of variables");
            Check(Regex.Matches(xml,"<w:drawing>").Count==2 && zip.Entries.Any(e=>e.FullName.EndsWith(".svg")) && zip.Entries.Any(e=>e.FullName.EndsWith(".png")),"the Word file holds both pictures as drawings, with PNG copies for older readers");
        }
        await page.SaveAsync(Path.Combine(output,"diagram.html"),"Diagram","html");
        string saved=await File.ReadAllTextAsync(Path.Combine(output,"diagram.html"));
        Check(saved.Contains("<svg") && saved.Contains("marker-end") && saved.Contains("Graphical model") && saved.Contains(exposure),"the saved HTML report holds the pictures with their arrowheads");
        await page.SaveAsync(Path.Combine(output,"diagram.pdf"),"Diagram","pdf");
        Check(new FileInfo(Path.Combine(output,"diagram.pdf")).Length>10_000,"the report with the diagrams prints to PDF");
        Check(Regex.Matches(saved,"<svg [^>]*data-statsdirect-diagram=").Count==2,"each picture in the saved HTML report still carries its diagram");
        // For a local look at the item (see README.md): keep the files that the report saved.
        var keep=Environment.GetEnvironmentVariable("STATSDIRECT_GM_KEEP_REPORT");
        if(!string.IsNullOrEmpty(keep))
            foreach(var name in new[]{"diagram.docx","diagram.html","diagram.pdf"})File.Copy(Path.Combine(output,name),Path.Combine(Directory.CreateDirectory(keep).FullName,name),true);

        // Iain's report of 23 December 2026: closing the report without saving it went to the first tab, the workbook. A window
        // that closes returns to the window that was in front before it: here the Graphical Model Designer tab, where Add to report was chosen.
        view.Window.Activate();
        await Js("eventsForTest.length=0;");
        await Click("#report");
        await Answered("the host answered Add to report before the report closes");
        await Wait(()=>Task.FromResult(main.ActiveMdiChild==report && Tabs(main).SelectedTab==TabOf(main,report)),"the report is in front after Add to report");
        Check(Tabs(main).TabPages.IndexOf(TabOf(main,view.Window))>0,"the Graphical Model Designer tab is not the first tab");
        typeof(StatsDirectForm).GetProperty("Dirty",Members)!.SetValue(report,false);
        report.Close();
        await Task.Delay(500);   // the row of tabs activates a window a moment after its own change
        Check(main.ActiveMdiChild==view.Window && Tabs(main).SelectedTab==TabOf(main,view.Window),
            "closing the report returns to the Graphical Model Designer tab, which was in front before it, not to the first tab");

        await EditFromSavedReport(main,view,Path.Combine(output,"diagram.html"),item.GetProperty("diagram").GetString(),title);
    }

    private static Task DoubleClick(frmReportWebView report,int picture)=>ReportJs(report,
        "const s=document.querySelectorAll('.report-entry .report-media svg')["+picture+"];s.scrollIntoView({block:'center'});const r=s.getBoundingClientRect();"+
        "document.elementFromPoint(r.left+r.width/2,r.top+r.height/2).dispatchEvent(new MouseEvent('dblclick',{bubbles:true,cancelable:true,clientX:r.left+r.width/2,clientY:r.top+r.height/2}));");

    // The report and the designer are open, and both of the report's items hold the diagram that is on screen in the designer.
    private static async Task EditFromReport(frmMain main,GraphicalModelsView view,frmReportWebView report,string sent,string title)
    {
        string kept=JsonSerializer.Deserialize<string>(await ReportJs(report,"return document.querySelector('.report-entry svg').getAttribute('data-statsdirect-diagram');"))!;
        Check(JsonNode.DeepEquals(JsonNode.Parse(kept),JsonNode.Parse(sent)),"the picture in the report carries the diagram that the page sent");
        long revision=report.LearningReport.Revision;
        async Task Shown(string test,string label){await Wait(()=>Task.FromResult(main.ActiveMdiChild==view.Window && Tabs(main).SelectedTab==TabOf(main,view.Window)),"the Graphical Model Designer comes to the front");await WaitJs(test,label);}
        report.Activate();
        await Js("eventsForTest.length=0;");
        await DoubleClick(report,0);
        await Shown("eventsForTest.some(m=>m.type==='opened') && t('#activity')==="+JsonSerializer.Serialize("This is the diagram in "+report.Text+"."),"a double-click on the diagram that is on screen shows it");
        await Expect("!q('#confirm').open && t('#stats').includes('5 linked')","without a question, and with its links still checked");
        await Change("title","Changed in the designer");
        report.Activate();
        await DoubleClick(report,1);
        await Shown("q('#confirm').open && t('#ask')==='Discard unsaved changes?'","with other work on screen it asks first");
        await Click("#confirm button[value=cancel]");
        await Expect("q('#title').value==='Changed in the designer'","Cancel keeps that work");
        // Edit diagram in the report's menu asks the page for the diagram under the pointer, and goes the same way.
        report.Activate();
        await ReportJs(report,"const s=document.querySelector('.report-entry .report-media svg');s.dispatchEvent(new MouseEvent('contextmenu',{bubbles:true,cancelable:true}));");
        var target=await report.LearningReport.CallAsync("contextTarget");
        string asked=(await report.LearningReport.CallAsync("contextDiagram")).GetString();
        Check(target.GetProperty("diagram").GetBoolean() && asked==kept,"a right-click on the picture knows that it is a diagram, and gives it");
        Check(main.EditDiagram(asked,report.Text),"Edit diagram opens it");
        await Shown("q('#confirm').open","and asks about the work on screen as well");
        await Click("#yes");
        await WaitJs("t('#activity')==="+JsonSerializer.Serialize("Opened the diagram in "+report.Text+". Add to report adds the changed diagram as a new item."),"Discard opens the diagram of the report");
        await Expect("q('#title').value==="+JsonSerializer.Serialize(title)+" && t('#subtitle')==='Not saved as a file' && t('#stats').includes('5 variables')","as it was put there, without a file of its own");
        Check(report.LearningReport.Revision==revision,"the report is unchanged by all of this");
        // A picture whose copy was damaged outside StatsDirect names the report and the way on.
        var (said,refused)=(new List<string>(),GraphicalModelsView.Refused);
        GraphicalModelsView.Refused=said.Add;
        try{Check(!main.EditDiagram("{\"format\":\"StatsDirect-DAG\"}",report.Text) && said.Count==1 && said[0]=="The diagram in "+report.Text+" cannot be edited, because the copy of it in the picture is damaged. Open the diagram's own file if you saved one, or draw it again.","a damaged diagram is refused in plain words");}
        finally{GraphicalModelsView.Refused=refused;}
        await Known("same same same same same","its columns are found in the worksheet, with nothing to confirm");
        report.Activate();
    }

    // The next day: the designer is closed, and the report is opened from its file.
    private static async Task EditFromSavedReport(frmMain main,GraphicalModelsView view,string file,string sent,string title)
    {
        view.Dispose();
        Check(!main.MdiChildren.OfType<frmGraphicalModels>().Any(),"the designer is closed");
        Check(main.OpenFile(file,false),"the saved report opens");
        var report=main.MdiChildren.OfType<frmReportWebView>().Single();
        await report.LearningReport.Ready;
        await WaitReport(report,"document.querySelectorAll('.report-entry .report-media svg').length===2","with its two diagrams");
        await DoubleClick(report,1);
        await Wait(()=>Task.FromResult(main.MdiChildren.OfType<frmGraphicalModels>().Count()==1),"a double-click starts the designer");
        using var again=main.MdiChildren.OfType<frmGraphicalModels>().Single().View;
        browser=(WebView2)again.Controls["browser"];
        await Wait(()=>Task.FromResult(browser.CoreWebView2!=null),"its page starts");
        await WaitJs("document.querySelector('#activity') && document.querySelector('#activity').textContent.startsWith("+JsonSerializer.Serialize("Opened the diagram in "+report.Text+".")+") && document.querySelector('#title').value==="+JsonSerializer.Serialize(title),"and it opens the diagram of the saved report");
        Check(!again.Window.Text.EndsWith("*"),"which has no unsaved changes");
        await Task.Delay(1500);
        await Expect("!t('#map').includes('?') && q('#reviewArea').hidden && t('#stats').endsWith('5 linked')","and it looks as it did when it went into the report");
        Check(!report.Dirty,"the saved report is unchanged");
    }
}

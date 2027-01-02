using Microsoft.Web.WebView2.Core;
using StatsDirect.R;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using System.Reflection;
using System.Text.Json.Nodes;

internal static partial class Program
{
    const BindingFlags Members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static int checks, unhandled;
    static readonly string root = Path.Combine(Path.GetTempPath(), "StatsDirect-learning-checks-" + Guid.NewGuid().ToString("N"));
    static readonly string artifacts = Environment.GetEnvironmentVariable("STATSDIRECT_LEARNING_ARTIFACTS") ?? root;
    static object Field(object o,string n)=>o.GetType().GetField(n,Members)!.GetValue(o)!;
    static void Check(bool yes,string label){if(!yes)throw new Exception(label);checks++;Console.WriteLine("PASS "+label);}
    static async Task Wait(Func<bool> yes,string label,int ms=15000){var until=DateTime.UtcNow.AddMilliseconds(ms);while(!yes()&&DateTime.UtcNow<until)await Task.Delay(30);Check(yes(),label);}
    static async Task<JsonNode> JS(LearningView view,string code)=>JsonNode.Parse(await view.Browser.CoreWebView2.ExecuteScriptAsync(code));
    [STAThread] static int Main()
    {
        if (Environment.GetEnvironmentVariable("STATSDIRECT_SYNTHETIC_R_DATA") == "wait" &&
            Environment.GetCommandLineArgs().ElementAtOrDefault(1) == "--vanilla")
        {
            Thread.Sleep(30000);
            return 1;
        }
        ApplicationConfiguration.Initialize();Directory.CreateDirectory(root);Directory.CreateDirectory(artifacts);
        // an exception that escapes to the UI thread is a defect: printed and failed here, not shown in WinForms' Continue/Quit dialog
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => { unhandled++; Console.WriteLine("UNHANDLED exception on the UI thread: " + e.Exception); };
        var assembly=typeof(frmMain).Assembly;
        var license=assembly.GetCustomAttributes().Single(a=>a.GetType().Name=="SpreadsheetGearLicenseAttribute");
        SpreadsheetGear.Factory.SetSignedLicense((string)license.GetType().GetProperty("LicenseString")!.GetValue(license)!);
        var appType=assembly.GetType("StatsDirect.UI.SdApplication")!;
        var app=appType.GetProperty("SoleInstance",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        using var main=new frmMain();appType.GetProperty("MainWindow",Members)!.SetValue(app,main);
        foreach(var (evt,method) in new[]{("Load","frmMain_Load"),("Shown","frmMain_Shown"),("FormClosing","frmMain_FormClosing"),("FormClosed","frmMain_FormClosed")})
        {
            // One check runs StatsDirect's own closing handler, which ends the process.
            if (evt == "FormClosed" && Environment.GetEnvironmentVariable("STATSDIRECT_LEARNING_ONLY") == "gemini-exit") continue;
            var e=typeof(frmMain).GetEvent(evt)!;e.RemoveEventHandler(main,typeof(frmMain).GetMethod(method,Members)!.CreateDelegate(e.EventHandlerType!,main));
        }
        string mode = Environment.GetEnvironmentVariable("STATSDIRECT_LEARNING_ONLY");
        // A Windows-subsystem live run has no console. Google owns the browser sign-in.
        // Record the test's pass/fail lines only, in the explicitly selected test folder.
        using var liveLog = mode == "gemini-doc-live" && artifacts != root
            ? new StreamWriter(Path.Combine(artifacts, "gemini-document.log")) { AutoFlush = true } : null;
        if (liveLog != null) Console.SetOut(liveLog);
        bool showWorksheetPreview = mode is "worksheet-ai-show" or "worksheet-ai-analysis-show";
        main.StartPosition = showWorksheetPreview ? FormStartPosition.CenterScreen : FormStartPosition.Manual;
        if (showWorksheetPreview) main.WindowState = FormWindowState.Maximized;
        else main.Location = new(-16000, -16000);
        main.Size = new(1500, 1000);
        main.ShowInTaskbar = showWorksheetPreview;
        int exit = 1;
        main.Shown += async (_, _) =>
        {
            try
            {
                if (mode == "reliability-desktop") { await TestDesktopReliability(main); TestDocumentRecovery(); }
                else if (mode == "reliability-ai") await TestChatGPTBoundaries();
                else if (mode == "calculations")
                {
                    main.EnsureStartupDocument();
                    await Task.Delay(100);
                    await TestCalculations(main, (frmSpreadsheetGear)main.ActiveMdiChild);
                }
                else if (mode == "file-integrity")
                {
                    main.EnsureStartupDocument();
                    await Task.Delay(100);
                    await TestFileInterop(main, (frmSpreadsheetGear)main.ActiveMdiChild);
                    CheckWorksheetLocaleNumberAcquisition();
                    await TestFullReport(main);
                }
                else if (mode == "search-replace") await TestSearchAndReplace(main);
                else if (mode == "first-row-blank") await TestFirstRowBlank(main);
                else if (mode == "matched-to-groups") await TestMatchedToGroups(main);
                else if (mode == "filtered-replay")
                {
                    await TestFilteredReplay(main);
                    await TestSavedRunRereads(main);
                    await TestSearchAndReplace(main);
                    await TestFirstRowBlank(main);
                    await TestMatchedToGroups(main);
                }
                else if (mode == "ai-connection")
                {
                    await RunAIConnectionFixture(main);
                    await TestLearningDisclosureBoundaries(main);
                    await TestManagedProviders(main);
                }
                else if (mode == "learning-boundaries") await TestLearningDisclosureBoundaries(main);
                else if (mode == "managed-providers") await TestManagedProviders(main);
                else if (mode == "audit-worksheet") await AuditWorksheet(main);
                else if (mode == "audit-copilot") Check(await AuditCopilot(main) == 0, "Local definitions, retry history and compact prompts agree with the controls");
                else if (mode == "audit-review") Check(await AuditLearningNotice(main) == 0, "Learning reports worksheet omissions when it lists the source");
                else if (mode == "audit-lesson") await AuditLessonReuse(main);
                else if (mode == "audit-gemini") await AuditGemini(main);
                else if (mode == "gemini-level") await TestGeminiLevel(main);
                else if (mode == "gemini") { await TestGemini(main); await TestGeminiLevel(main); }
                else if (mode == "gemini-setup-live") await TestAntigravityRealDownload();
                else if (mode == "gemini-exit") await CloseMainWindowWithGemini(main);
                else if (mode == "gemini-live") await TestGeminiLive();
                else if (mode == "gemini-doc-live") await TestGeminiDocument(main, true);
                else if (mode == "claude") { await TestClaudeTransport(); await TestClaude(main); }
                else if (mode == "copilot-economy")
                {
                    await TestCopilotPairedWorkflow(main);
                    await TestCopilotPaneContinuation(main); await TestCopilotEconomy(main); await TestCopilotReplay(main, true);
                }
                else if (mode == "copilot-replay") await TestCopilotReplay(main, true);
                else if (mode == "copilot-request") await TestCopilotRequest(main);
                else if (mode == "report-answer") await TestAnswerReport(main);
                else if (mode == "copilot")
                {
                    TestCopilotLivePolicy(); CheckCopilotLocalResult(); CheckCopilotLocalSummary(); CheckCopilotPrompt(main);
                    await TestCopilotUsage(); await TestCopilotContinuation(); await TestCopilotPairedWorkflow(main);
                    await TestCopilotPaneContinuation(main); await TestCopilotEconomy(main); await TestCopilotReplay(main, true);
                    await TestCopilotClient(); await TestCopilot(main);
                }
                else if (mode == "streaming") await TestStreaming(main);
                else if (mode == "copilot-live") await RunLiveAI(main, AIProvider.MicrosoftCopilot);
                else if (mode == "claude-live") await RunLiveAI(main, AIProvider.Claude);
                else if (mode == "worksheet-ai") await RunWorksheetAssistantFixture(main);
                else if (mode == "worksheet-ai-analysis") await RunWorksheetAnalysisFixture(main);
                else if (mode == "script-ai-r-session") await RunScriptAIConversationFixture(main);
                else if (mode == "worksheet-ai-analysis-show") await ShowWorksheetAnalysisDemo(main);
                else if (showWorksheetPreview) await ShowWorksheetAssistantDemo(main);
                else await Run(main);
                Console.WriteLine($"PASS {checks} Windows Learning/AI/R setup checks");
                exit = 0;
            }
            catch (Exception ex) { Console.WriteLine("FAIL " + ex); }
            finally
            {
                if (!showWorksheetPreview || exit != 0)
                {
                    foreach (var child in main.MdiChildren) child.Dispose();
                    main.Close();
                }
            }
        };
        Application.Run(main);
        if (unhandled > 0) { Console.WriteLine($"FAIL {unhandled} unhandled exception(s) on the UI thread"); return 1; }
        return exit;
    }
    static async Task Run(frmMain main)
    {
        await TestDesktopReliability(main);
        TestDocumentRecovery();
        main.EnsureStartupDocument();await Task.Delay(100);
        Check(main.MdiChildren.Length==1&&main.ActiveMdiChild is frmSpreadsheetGear,"ordinary startup opens one blank worksheet without a chooser");
        main.EnsureStartupDocument();Check(main.MdiChildren.Length==1,"startup preserves an already-open document");
        var grid=(frmSpreadsheetGear)main.ActiveMdiChild;
        var node=Environment.GetEnvironmentVariable("STATSDIRECT_TEST_NODE")??throw new Exception("Set STATSDIRECT_TEST_NODE to an absolute Node executable path.");
        TestSecurityLevelResolution();
        TestPackageInstructions();
        TestQuestionLines();
        TestUntitledColumnsRule();
        var securityLevel = AISecurityLevel.Unrestricted;
        using var tutor=new ChatGPTTutor(node,Path.Combine(root,"mock-account"),Path.Combine(AppContext.BaseDirectory,"Tutor"),Path.Combine(AppContext.BaseDirectory,"mock-server.mjs"))
        { ReadSecurityLevel = () => securityLevel };
        using var service=new LearningService(main,Path.Combine(root,"Learning"),tutor);
        typeof(frmMain).GetField("learning",Members)!.SetValue(main,service);
        var menu=(MenuStrip)Field(main,"mnuMain");var help=menu.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text.Replace("&","")=="Help");
        Check(menu.Items.OfType<ToolStripMenuItem>().TakeLast(2).Select(i=>i.Text.Replace("&","")).SequenceEqual(new[]{"Window","Help"}),"main menu ends with Window then Help");
        var helpItems=help.DropDownItems;int exampleIndex=helpItems.IndexOfKey("exampleWorkbookMenuItem");
        int aboutIndex=helpItems.IndexOfKey("aboutsStatsDirectToolStripMenuItem");
        Check(aboutIndex==helpItems.Count-1&&exampleIndex<helpItems.IndexOfKey("checkForUpdatesToolStripMenuItem")&&helpItems.IndexOfKey("checkForUpdatesToolStripMenuItem")<aboutIndex&&helpItems[aboutIndex-1] is ToolStripSeparator,"Help ends with Example workbook, Check for Updates and About StatsDirect last, matching Mac");
        Check(!menu.Items.OfType<ToolStripMenuItem>().Any(i=>i.Text.Replace("&","")=="Tools")
            && menu.Items.OfType<ToolStripMenuItem>().Where(i=>i!=help).All(i=>!i.DropDownItems.ContainsKey("checkForUpdatesToolStripMenuItem")),
            "Tools is retired and update checking remains only in Help");
        string examplePath=Path.Combine(AppContext.BaseDirectory,"Data","test.xlsx");
        byte[] exampleBytes=File.ReadAllBytes(examplePath);
        help.DropDownItems["exampleWorkbookMenuItem"]!.PerformClick();
        await Wait(()=>main.ActiveMdiChild is frmSpreadsheetGear example&&example!=grid,"Help > Example workbook opens a separate data document");
        var example=(frmSpreadsheetGear)main.ActiveMdiChild;
        Check(example.WindowInformation.IsNew&&example.Path==null&&example.Text=="Example workbook","example opens as an unsaved working copy so Save uses Save As");
        var exampleView=(SpreadsheetGear.Windows.Forms.WorkbookView)Field(example,"workbookView");
        exampleView.GetLock();
        try
        {
            Check(exampleView.ActiveWorkbook.Worksheets.Count>1,"example workbook retains its supplied worksheets");
            exampleView.ActiveWorksheet.Cells[0,0].Value="Edited in a working copy";
            Check((string)exampleView.ActiveWorksheet.Cells[0,0].Value=="Edited in a working copy","example workbook is editable");
        }
        finally{exampleView.ReleaseLock();}
        Check(File.ReadAllBytes(examplePath).SequenceEqual(exampleBytes),"editing the example leaves the installed workbook unchanged");
        typeof(StatsDirectForm).GetProperty("Dirty",Members)!.SetValue(example,false);example.Close();grid.Activate();
        var toolbar = WorksheetRibbon(main);
        await Wait(() => main.ActiveMdiChild == grid && toolbar.Items["learnToolStripButton"] is { Available: true, Enabled: true },
            "the worksheet ribbon exposes Learn");
        toolbar.Items["learnToolStripButton"]!.PerformClick();
        await Wait(() => service.View is { IsDisposed: false } && main.ActiveMdiChild == service.View,
            "Learn opens the existing course from the worksheet ribbon");
        var view = service.View;
        await view.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));await Task.Delay(250);
        var bundledLessons = LearningJson.Read(Path.Combine(AppContext.BaseDirectory, "Learn", "lessons.json"), 2_000_000).AsArray();
        var renderedLessonIds = (await JS(view, "Array.from(document.querySelectorAll('[data-lesson]'), lesson => lesson.dataset.lesson)")).AsArray();
        Check(bundledLessons.Select(lesson => lesson.S("id")).SequenceEqual(renderedLessonIds.Select(id => id.GetValue<string>())),
            "all bundled lesson IDs render in order in Windows WebView2");
        grid.Activate();
        await Wait(() => main.ActiveMdiChild == grid, "the worksheet is active before using Help > Learning");
        help.DropDownItems["learningMenuItem"]!.PerformClick();
        await Wait(() => main.ActiveMdiChild == view && service.View == view, "Help > Learning reactivates the existing learning document");
        Check(File.Exists(Path.Combine(service.Storage,"portfolio.json")),"initial learning record is saved locally");
        help.DropDownItems["learningOptionsMenuItem"]!.PerformClick();await Task.Delay(150);
        Check((await JS(view,"Boolean(document.getElementById('statisticalSkills'))")).GetValue<bool>(),"Help > Learning Options selects the settings view");
        await JS(view,"document.getElementById('statisticalSkills').value='advanced';document.getElementById('statisticalSkills').dispatchEvent(new Event('input'));document.getElementById('courseTitle').value='Local assessment course';document.getElementById('courseTitle').dispatchEvent(new Event('input'));document.getElementById('assessmentType').value='self';document.getElementById('assessmentType').dispatchEvent(new Event('change'));");
        await Wait(() =>
            service.State?["learning"].S("statisticalSkills") == "advanced" &&
            service.State?["training"].S("courseTitle") == "Local assessment course" &&
            service.State?["training"].S("assessmentType") == "self",
            "learner, course and assessment preferences persist as edited");
        using(var shot=File.Create(Path.Combine(artifacts,"learning-options.png")))await view.Browser.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,shot);
        Check((await JS(view,"document.adoptedStyleSheets.some(s=>s===globalThis.statsDirectPrintFooter)")).GetValue<bool>(),"a lesson has page numbers at the foot of its prints, by Ctrl+P too");
        await TestSaveStatus(service,view);
        await TestCourses(service,view);
        await TestTutor(tutor);
        await TestTutorWorkspacePolicy(node);
        await TestAIConnection();
        await TestLearningSelection(service,view);
        await TestConsent(main,service,view,grid);
        await TestParity(main,service,grid);
        await TestFileInterop(main,grid);
        await TestConversationR(main,service,grid);
        view = await TestLearningReplay(main,service,view,grid);
        view = await TestLearningRecovery(main,service,view);
        await TestCalculations(main,grid);
        await TestExports(service,view);
        await TestRSetup(main);
        await TestReportWorkbookDefault(main,service,grid);
        await TestFilteredReplay(main);
        await TestSavedRunRereads(main);
        await TestSearchAndReplace(main);
        await TestComposerKeys(service);
        await TestAISecurityLevels(main, service, view, level => securityLevel = level);
        await TestHelpTopics(main,service);
        view.Close();await Task.Delay(80);service.Show(true);await service.View.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));await Task.Delay(100);
        Check((await JS(service.View,"document.getElementById('statisticalSkills').value")).GetValue<string>()=="advanced","reopening Learning restores learner settings from disk");
        service.View.Close();await Task.Delay(80);
        string portfolio=Path.Combine(service.Storage,"portfolio.json"),valid=File.ReadAllText(portfolio);
        var damaged=JsonNode.Parse(valid);damaged["identity"]=null;string invalid=damaged.ToJsonString();File.WriteAllText(portfolio,invalid);
        try
        {
            service.Show(true);await Reject(()=>service.View.Ready.Task.WaitAsync(TimeSpan.FromSeconds(20)),"malformed nested portfolio is rejected by the shared validator before options open");
            Check(File.ReadAllText(portfolio)==invalid,"failed restore preserves the original portfolio bytes");
        }
        finally{service.View.Close();File.WriteAllText(portfolio,valid);}
        var invalidContext=JsonNode.Parse(valid);invalidContext["rContexts"]=new JsonObject{["bad"]=new JsonObject{["rSource"]=42}};
        string invalidReplay=invalidContext.ToJsonString();File.WriteAllText(portfolio,invalidReplay);
        try
        {
            service.Show(false);await Reject(()=>service.View.Ready.Task.WaitAsync(TimeSpan.FromSeconds(20)),"malformed local R metadata is rejected before restoring the portfolio");
            Check(File.ReadAllText(portfolio)==invalidReplay,"invalid R metadata leaves the saved file untouched");
        }
        finally{service.View.Close();File.WriteAllText(portfolio,valid);}
    }
}

using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.WinForms;
using SpreadsheetGear;
using StatsDirect.Configuration;
using StatsDirect.R;
using StatsDirect.UI;
using StatsDirect.UI.HtmlHelp;
using System.Drawing;
using System.Windows.Forms;

// The whole guide in the real main window, which stays offscreen: nothing is sent as keystrokes, the pointer is not used and
// the desktop focus is left alone.  The worked example of the Help page is followed: the training data of the Example workbook,
// weighting for the people who were trained, then matching without and with a caliper.
internal static partial class Program
{
    // What a user may type about eligibility: plain text, whatever characters it holds.
    private const string Eligibility = "Unemployed adults <25 & over, enrolled 1975 to 1977; earnings \"measured\" in 1978";

    private static async Task Guide(frmMain main, bool continueInR)
    {
        var root = Submenu(main.MainMenuStrip.Items, "Analysis");
        var regression = Submenu(root.DropDownItems, "Regression and Correlation");
        var item = Submenu(regression.DropDownItems, Title);
        int index = regression.DropDownItems.IndexOf(item);
        Check(item.Name == "propensityMenuItem" && LabelOf(item) == Title, "exact menu caption and command");
        Check(item.Tag?.ToString()?.Contains("help=" + HelpTopic) == true, "F1 on the menu item opens the chapter's Help topic");
        Check(index == regression.DropDownItems.Count - 1 &&
              LabelOf(regression.DropDownItems[index - 1]) == "Cox (Proportional Hazards) Regression",
              "last command under Regression and Correlation, after Cox");
        // Typing "propensity" in Analyse found nothing in the first candidate of 5.4.18.
        var listed = main.WorksheetCommands().Where(c => c.Item == item).ToArray();
        Check(listed.Length == 1 && listed[0].IsGuide && listed[0].Operation == "" && listed[0].MenuPath == "Analysis › Regression and Correlation",
            "listed once among the worksheet commands, as a guide and not an operation");
        foreach (string typed in new[] { "propensity", "Propensity Scores", "propensity regression" })
            Check(WorksheetCommandPicker.Search(main.WorksheetCommands(), typed).FirstOrDefault()?.Item == item, "Analyse finds it first for: " + typed);
        Check(WorksheetCommandPicker.Catalogue(main.WorksheetCommands()).Split('\n')
                .Single(line => line.StartsWith("Analysis › Regression and Correlation:", StringComparison.Ordinal)).EndsWith("; " + Title, StringComparison.Ordinal),
            "the method list that Claude, Copilot and Gemini are given names it under its menu");
        var original = File.ReadAllBytes(DistributedExample.BundledPath);
        Check(DistributedExample.Matches(DistributedExample.BundledPath), "bundled example fingerprint matches");
        main.OpenExampleWorkbook();
        var grid = (frmSpreadsheetGear)main.ActiveMdiChild;
        Check(grid.IsDistributedExample && !grid.Dirty && grid.Path == null, "built-in example opens as a clean unsaved working copy");
        var view = grid.workbookView;
        view.WithLock(() =>
        {
            var sheet = view.ActiveWorkbook.Worksheets["Regression"];
            view.ActiveWorksheet = sheet;
            sheet.Cells["A1"].Select();
            sheet.WindowInfo.ScrollRow = 0;
            sheet.WindowInfo.ScrollColumn = 0;
        });
        Check(item.Enabled && item.Available, "menu available with Regression worksheet");
        var reg = view.WithLock(() => view.ActiveWorksheet);
        var otherSheet = view.WithLock(() => view.ActiveWorkbook.Worksheets.Cast<IWorksheet>().First(w => w != reg && w.Visible == SheetVisibility.Visible));
        Check(view.WithLock(() => view.ActiveCell.Column == 0 && view.ActiveCell.Row == 0),
            "the example starts at the beginning of the worksheet");
        var data = PropensitySheet.Read(grid);
        Check(data.sheet == "Regression" && data.example && data.type == "sheet", "verified Regression worksheet reaches local analysis");
        var columns = data.columns.ToDictionary(c => c.letter);
        Check(columns.Count > 10 && columns.ContainsKey("CH") && columns.ContainsKey("CW") && !columns.ContainsKey("CX"), "original columns retained, the training data and the funnel plot's hospitals follow them without a gap and the empty column after the data is not offered");
        var block = data.columns.SkipWhile(c => c.letter != "CI").Take(10).ToArray();
        Check(block.Select(c => c.letter).SequenceEqual(new[] { "CI", "CJ", "CK", "CL", "CM", "CN", "CO", "CP", "CQ", "CR" }),
            "training variables occupy CI through CR");
        Check(block.Select(c => c.name).SequenceEqual(Headings), "all ten training headings");
        Check(block.All(c => c.values.Length == 614 && c.values.All(v => v != null)), "614 complete aligned records");
        Check(columns["CJ"].values.Count(v => Equals(v, 1d)) == 185 && columns["CJ"].values.Count(v => Equals(v, 0d)) == 429,
            "185 participants and 429 controls");
        Check(Equals(columns["CI"].values[0], "NSW1") && Equals(columns["CI"].values[^1], "PSID429") &&
            Equals(columns["CM"].values[0], "black") && Math.Abs((double)columns["CR"].values[^1] - 1495.459) < 1e-8,
            "mixed types and first/last row alignment");
        Check(!main.MdiChildren.Any(c => c is frmScript or frmReportWebView), "no result or R window on entry");

        var tabs = (TabControl)grid.WindowInformation.TabPage.Parent;
        await Open();
        var guide = main.MdiChildren.OfType<frmPropensity>().Single();
        var browser = (WebView2)guide.Controls["browser"];
        var page = guide.WindowInformation.TabPage;
        var originalSize = main.Size;
        int sectionCount = 0;
        async Task<string> Js(string code) => await browser.CoreWebView2.ExecuteScriptAsync(
            "(()=>{const q=s=>document.querySelector(s),role=x=>q('[data-role='+x+']')?.dataset.bound;" + code + "})()");
        Task Until(string code, string label) => Wait(async () => await Js("return !!(" + code + ")") == "true", label);
        async Task Click(string selector)
        {
            var literal = JsonSerializer.Serialize(selector);
            await Until($"q({literal}) && !q({literal}).disabled", selector + " enabled");
            // Closing the tab can dispose the browser before it replies: the disposal and the removal of the tab are what is checked.
            if (selector == "#close")
            {
                var closing = guide;
                var closingTab = closing.WindowInformation.TabPage;
                try { await Js("q('#close').click()"); }
                catch (InvalidOperationException) when (closing.IsDisposed || closing.Disposing) { }
                await Wait(() => Task.FromResult(closing.IsDisposed && !tabs.TabPages.Contains(closingTab)),
                    "Close disposes the analysis and removes its tab");
                return;
            }
            if (await Js($"q({literal}).click(); return true") != "true")
                throw new InvalidOperationException("Cannot use " + selector);
            await Task.Delay(75);
        }
        async Task Choose(string selector, string value)
        {
            var element = JsonSerializer.Serialize(selector);
            var choice = JsonSerializer.Serialize(value);
            await Until($"q({element}) && !q({element}).disabled", selector + " editable");
            Check(await Js($"const e=q({element}); e.value={choice}; if (e.value!=={choice}) return false; " +
                "e.dispatchEvent(new Event('input',{bubbles:true})); e.dispatchEvent(new Event('change',{bubbles:true})); return true;") == "true",
                "choose " + selector + " = " + value);
            await Task.Delay(75);
        }
        async Task Column(string letter)
        {
            var selector = "[data-column='" + letter + "']";
            if (await Js("return !!q(" + JsonSerializer.Serialize(selector) + ")") != "true")
                await Choose("#search", letter);
            await Click(selector);
        }
        async Task ExplicitCheck(string selector)
        {
            if (await Js("return !!q(" + JsonSerializer.Serialize(selector) + ")?.checked") != "true")
                await Click(selector);
        }
        async Task Open()
        {
            item.PerformClick();
            await Wait(() => Task.FromResult(main.ActiveMdiChild is frmPropensity current &&
                current.Visible && ((WebView2)current.Controls["browser"]).CoreWebView2 != null), "menu opens guide in the main window");
        }
        async Task Tab(StatsDirectForm document)
        {
            tabs.SelectedTab = document.WindowInformation.TabPage;
            await Wait(() => Task.FromResult(main.ActiveMdiChild == document && tabs.SelectedTab == document.WindowInformation.TabPage),
                "selected tab " + document.Text);
        }
        var help = (HelpService)typeof(SdApplication).GetField("htmlHelp", Members)!.GetValue(SdApplication.SoleInstance)!;
        async Task VerifyHelp(StatsDirectForm owner, string entry)
        {
            try
            {
                await Wait(() => Task.FromResult(help.IsVisible && help.IsDocked && help.View != null),
                    entry + " opens the normal docked Help pane");
                await help.View.Ready.WaitAsync(TimeSpan.FromSeconds(25));
                var core = help.View.Browser.CoreWebView2;
                await Wait(async () => core.Source == Chapter && await core.ExecuteScriptAsync(
                    "document.readyState==='complete' && document.querySelector('h1')?.innerText.trim() === 'Propensity Scores and Regression' && " +
                    "/matching/i.test(document.body.innerText) && /weighting/i.test(document.body.innerText) && /Balance and overlap/i.test(document.body.innerText) && " +
                    "/Example/.test(document.body.innerText) && /Earnings 1978/.test(document.body.innerText)") == "true",
                    entry + " displays the local chapter with matching, weighting, balance and the worked example");
                if (entry == "Help button")
                {
                    const string refs = "https://help.statsdirect.invalid/references/reference_list.htm#";
                    var back = (ToolStripButton)help.View.GetType().GetField("back", Members)!.GetValue(help.View)!;
                    foreach (string anchor in new[] { "ref-rosenbaum-1983", "ref-greifer-2026-b", "ref-ho-2026-a" })
                    {
                        string id = JsonSerializer.Serialize(anchor);
                        await core.ExecuteScriptAsync($"document.querySelector('a[href$=\"#{anchor}\"]').click()");
                        await Wait(async () => core.Source == refs + anchor && back.Enabled &&
                            await core.ExecuteScriptAsync("document.readyState==='complete' && (()=>{" +
                                $"const e=document.getElementById({id})?.closest('p'), pane=document.querySelector('#topic');" +
                                "if(!e || !pane || !e.querySelector('a[href^=\"https://\"]'))return false;" +
                                "const y=e.getBoundingClientRect().top, box=pane.getBoundingClientRect();" +
                                "return y>=box.top-2 && y<box.bottom-5 && y>=-2 && y<innerHeight-5;})()") == "true",
                            "docked Help opens the visible reference " + anchor);
                        back.PerformClick();
                        await Wait(async () => core.Source == Chapter && await core.ExecuteScriptAsync(
                            "document.readyState==='complete' && document.querySelectorAll(" +
                            "'a[href^=\"../references/reference_list.htm#ref-\"]').length===16") == "true",
                            "Help Back returns to the chapter from " + anchor);
                    }
                }
            }
            finally { help.Hide(); }
            Check(!help.IsVisible && Offscreen(main) && main.ActiveMdiChild == owner, "closing Help preserves " + owner.Text);
        }
        async Task Pick(string address, string action, string role)
        {
            // The real selection bar is driven inside the message loop of the request for cells.
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using var driver = new System.Windows.Forms.Timer { Interval = 65 };
            driver.Tick += (_, _) =>
            {
                if (!main.IsSelecting) return;
                driver.Stop();
                try
                {
                    var prompt = main.Controls.Find("lblSelectionMessage", true).Single();
                    Check(main.ActiveMdiChild == grid && !main.MainMenuStrip.Enabled && prompt.Visible &&
                        prompt.Text.Contains(role, StringComparison.OrdinalIgnoreCase) &&
                        SdApplication.SoleInstance.ActiveHelpTopic == HelpTopic,
                        "ordinary worksheet prompt for " + role + " waits for confirmation");
                    view.WithLock(() => reg.Cells[address].Select());
                    if (action == "Escape")
                    {
                        var msg = Message.Create(view.Handle, 0x0100, (IntPtr)Keys.Escape, IntPtr.Zero);
                        Check(Application.FilterMessage(ref msg), "Escape handled inside the selection bar");
                    }
                    else ((Button)main.Controls.Find("cmd" + action, true).Single()).PerformClick();
                    Check(!main.IsSelecting, action + " ends worksheet selection");
                    done.SetResult(true);
                }
                catch (Exception error) { done.TrySetException(error); }
                finally { if (main.IsSelecting) main.NoteEndOfSelection(false); }
            };
            driver.Start();
            try
            {
                await Click("#pick");
                await done.Task.WaitAsync(TimeSpan.FromSeconds(12));
                await Wait(() => Task.FromResult(main.ActiveMdiChild == guide && tabs.SelectedTab == page &&
                    main.MainMenuStrip.Enabled && !main.IsSelecting), action + " returns to the original guide");
                await Until("q('#pick') && !q('#pick').disabled", "selection controls restored after " + action);
            }
            finally { if (main.IsSelecting) main.NoteEndOfSelection(false); }
        }
        async Task<string> EditBeforeRun()
        {
            var reports = main.MdiChildren.OfType<frmReportWebView>().ToArray();
            var scripts = main.MdiChildren.OfType<frmScript>().ToArray();
            var previous = reports.Single();
            var revision = previous.LearningReport.Revision;
            await Until("q('#editScript') && !q('#editScript').disabled && !q('#run').disabled", "both last-step actions available");
            Check(await Js("const e=q('#editScript'); e.focus(); return e.matches('button') && e.tabIndex>=0 && " +
                           "e===document.activeElement && e.innerText.trim()==='Edit R script…' && q('#run').classList.contains('primary')") == "true",
                "Edit R script is keyboard accessible and Run remains the primary action");
            await Click("#editScript");
            await Wait(() => Task.FromResult(main.ActiveMdiChild is frmScript active && !scripts.Contains(active)),
                "Edit R script brings a new document to the front");
            var draft = (frmScript)main.ActiveMdiChild;
            var draftTab = draft.WindowInformation.TabPage;
            var console = draft.InteractiveConsole;
            await console.Ready.WaitAsync(TimeSpan.FromSeconds(30));
            await Wait(async () => await console.ExecuteAsync(
                "(()=>{const e=document.querySelector('#script-source');return " +
                "document.querySelector('#script-tab')?.getAttribute('aria-selected')==='true' && " +
                "e?.getClientRects().length>0 && !e.disabled && !e.readOnly && e.value.includes('d <- data.frame(');})()") == "true",
                "the Script panel is visible and editable before running");
            var source = await console.GetScriptAsync();
            Check(source.Contains("includeEffect <- TRUE") && !source.Contains("NSW1") && !source.Contains("PSID429") &&
                  !source.Contains(Eligibility), "draft includes the approved outcome without IDs or the study note");
            Check(console.Session == null && !draft.LearningRunning && !console.HasOutput && !draft.Dirty,
                "opening an unedited draft starts no R session and produces no output");
            Check(tabs.SelectedTab == draftTab && tabs.TabPages.Contains(page) &&
                  main.MdiChildren.OfType<frmScript>().Count() == scripts.Length + 1,
                "one separate script opens and leaves the guide in place");
            draft.Close();
            await Wait(() => Task.FromResult(draft.IsDisposed && !tabs.TabPages.Contains(draftTab)),
                "an unedited draft closes without a save prompt");
            await Tab(guide);
            await Until("q('#editScript') && !q('#editScript').disabled && q('#run') && !q('#run').disabled",
                "the guide keeps its reviewed design ready to run");
            Check(main.MdiChildren.OfType<frmReportWebView>().Single() == previous &&
                  previous.LearningReport.Revision == revision && previous.LearningReport.SectionsWithPending == sectionCount,
                "editing creates no report and leaves existing sections untouched");
            return source;
        }
        async Task<(frmReportWebView report, JsonElement record)> Report(bool effect, int matched = 0)
        {
            int scripts = main.MdiChildren.OfType<frmScript>().Count();
            Check(await Js("return !q('#editScript')") == "true", "no outcome script before balance and overlap approval");
            string draft = null;
            if (effect)
            {
                await Click("#accept");
                await Click("#next");
                if (continueInR) draft = await EditBeforeRun();
            }
            await Click(effect ? "#run" : "#design");
            await Wait(() => Task.FromResult(main.ActiveMdiChild is frmReportWebView r &&
                r.LearningReport.SectionsWithPending == sectionCount + 1), "ordinary report selected and result received");
            await Until("q('#design') && !q('#design').disabled", "guide re-enabled after report");
            Check(main.MdiChildren.OfType<frmScript>().Count() == scripts, "Run leaves R windows alone");
            var report = (frmReportWebView)main.ActiveMdiChild;
            Check(!guide.IsDisposed && tabs.TabPages.Contains(page) && tabs.SelectedTab == report.WindowInformation.TabPage,
                "the report comes to the front and the guide stays open behind it");
            var record = await VerifyReport(report, ++sectionCount, effect, matched);
            if (draft != null)
            {
                // The draft and report are separate runs. Only their first-line timestamps can differ.
                static string Body(string text) => text.ReplaceLineEndings("\n").Split('\n', 2)[1].TrimEnd();
                var replay = RScriptWriter.Write(record, Title, FrameReader.Read);
                Check(replay.HasRecipe && !replay.DataUnavailable && Body(draft) == Body(replay.Text),
                    "the draft and the subsequent report reproduce the same analysis and worksheet rows");
                // Opt-in capture of this public example for independent checks of edited scripts.
                string folder = Environment.GetEnvironmentVariable("STATSDIRECT_PROPENSITY_SCRIPTS");
                if (!string.IsNullOrWhiteSpace(folder))
                {
                    if (!Path.IsPathFullyQualified(folder)) throw new InvalidOperationException("An absolute capture path is required.");
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "script-" + matched + ".R"), draft, new UTF8Encoding(false));
                }
            }
            return (report, record);
        }
        try
        {
            const string emptyRoles = "['exposure','outcome','baseline','id'].every(k=>role(k)==='')";
            await Until("q('#pool') && " + emptyRoles, "new analysis starts with no preselected columns on the verified Example");
            Check(await Js("return !q('#reset') && !q('#accept') && !q('#run') && !q('#design') && !q('#editScript')") == "true",
                "no automatic worked example or report action on entry");
            Check(Offscreen(main) && guide.MdiParent == main && !guide.Modal && guide.Text == Title &&
                  guide.WindowState == FormWindowState.Maximized && page.Text == Title && tabs.SelectedTab == page,
                  "ordinary maximised guide with a named tab, parent offscreen");
            Check(!frmMain.ToolbarShownFor(guide) && !guide.Dirty && guide.AvailablePanes.Count == 1 && guide.SelectedPane.Name == Title,
                  "ordinary document integration without worksheet toolbar");
            var core = browser.CoreWebView2;
            Check(core.Source == "about:blank" && !core.Settings.AreHostObjectsAllowed && !core.Settings.AreDevToolsEnabled,
                "analysis is embedded with no host object access or developer tools");
            Check(await Js("return q('meta[http-equiv=Content-Security-Policy]').content.includes(\"default-src 'none'\")") == "true",
                "deny-by-default content policy");
            // The page can reach nothing: its content policy refuses the request, and the host would answer 403 to any that got through.
            await core.ExecuteScriptAsync("window.webAnswerForTest='pending';fetch('https://www.statsdirect.com/').then(" +
                "r=>{window.webAnswerForTest='status '+r.status},()=>{window.webAnswerForTest='refused'})");
            await Wait(async () => await core.ExecuteScriptAsync("window.webAnswerForTest") is "\"refused\"" or "\"status 403\"",
                "a web request from the page is refused");
            var catalog = new HelpCatalog(SDConfiguration.HelpDirectory);
            Check(catalog.Resolve(HelpTopic.ToString())?.AbsoluteUri == Chapter && catalog.Resolve("PROPENSITY_SCORES")?.AbsoluteUri == Chapter,
                "Help catalog resolves the new alias and numeric context");
            await Click("#helpBtn");
            await VerifyHelp(guide, "Help button");
            guide.ShowHelp();
            await VerifyHelp(guide, "Guide context help");

            await Tab(grid);
            view.WithLock(() => reg.Cells["CJ2"].Select());
            var unrelated = (frmSpreadsheetGear)main.CreateGrid("Unrelated workbook");
            unrelated.workbookView.WithLock(() => unrelated.workbookView.ActiveWorksheet.Cells["B2"].Select());
            await Tab(guide);
            Check(SdApplication.SoleInstance.ActiveGrid?.Window == unrelated, "guide focus preserves the last active grid");
            await Click("#useSelection");
            await Until("q('#notice').innerText.includes('another workbook') && " + emptyRoles,
                "a range in another workbook cannot cause a previous valid selection to be reused");
            await Tab(unrelated);
            unrelated.Close();

            // A selection made on the wrong sheet must not replace the bound source or assign any role.
            await Tab(grid);
            view.WithLock(() => { view.ActiveWorksheet = otherSheet; });
            await Tab(guide);
            await Click("#useSelection");
            await Until("q('#notice').innerText.includes('Select columns on Regression') && " + emptyRoles,
                "wrong-sheet selection leaves all roles blank");
            await Tab(grid);
            view.WithLock(() => { view.ActiveWorksheet = reg; reg.Cells["CX1"].Select(); });
            await Tab(guide);
            await Click("#useSelection");
            await Until("q('#notice').innerText.includes('visible worksheet column') && " + emptyRoles,
                "an unheaded selection assigns no variable");
            await Tab(grid);
            view.WithLock(() => reg.Cells["CW1:CX1"].Select());
            await Tab(guide);
            await Click("#useSelection");
            await Until("q('#notice').innerText.includes('Column CX is hidden or has no heading') && " + emptyRoles,
                "a mixed selection containing an unheaded column assigns no variable");

            await Pick("CJ2", "Cancel", "treatment");
            await Until(emptyRoles, "Cancel leaves all roles empty");
            await Pick("CJ2:CK3", "OK", "treatment");
            await Until("q('#notice').innerText.includes('just one visible column') && " + emptyRoles,
                "two columns rejected for a single treatment role");
            await Pick("CJ3:CJ4", "OK", "treatment");
            await Until("role('exposure')==='CJ' && !role('outcome') && !role('baseline') && !role('id')",
                "choosing Training populates only treatment");
            await Pick("CR2", "Escape", "outcome");
            await Until("role('exposure')==='CJ' && !role('outcome')", "Escape preserves previous assignments");
            await Column("CR");
            await Until("role('outcome')==='CR' && !role('baseline') && !role('id')", "choose Earnings 1978");
            await Tab(grid);
            view.WithLock(() => reg.Cells["CK3:CQ4"].Select());
            await Tab(guide);
            Check(await Js("return role('baseline')===''") == "true", "selection changes never assign columns on their own");
            await Click("#useSelection");
            await Until("role('baseline')==='CK,CL,CM,CN,CO,CP,CQ' && !role('id')",
                "select seven baseline variables from the worksheet");
            Check(main.ActiveMdiChild == guide && view.WithLock(() => view.RangeSelection.Column == reg.Cells["CK3"].Column &&
                    view.RangeSelection.Row == 2 && view.RangeSelection.ColumnCount == 7 && view.RangeSelection.RowCount == 2),
                "selection import leaves the guide active and the worksheet range unchanged");
            await Click("[data-role='id']");
            await Column("CI");
            await Until("role('id')==='CI'", "choose the identifier explicitly");
            await Click("#next");
            await Until("q('#treated')?.value==='' && q('#scale')?.value===''", "no treatment or outcome coding supplied");
            await Choose("#treated", "1");
            await Choose("#scale", "continuous");
            await Click("#detect");
            await Tab(grid);
            await Open();
            Check(main.ActiveMdiChild == guide && main.MdiChildren.OfType<frmPropensity>().Count() == 1,
                "invoking the command again returns to the existing tab for this worksheet");
            await Until("q('#treated')?.value==='1' && q('#scale')?.value==='continuous'", "variable coding preserved");
            var other = (frmSpreadsheetGear)main.CreateGrid("Separate workbook");
            await Open();
            var secondary = (frmPropensity)main.ActiveMdiChild;
            Check(secondary != guide && secondary.Text.Contains(other.Text) && main.MdiChildren.OfType<frmPropensity>().Count() == 2,
                "another workbook gets a separate guide");
            await Tab(other);
            other.Close();
            await Wait(() => Task.FromResult(secondary.IsDisposed && !guide.IsDisposed && tabs.TabPages.Contains(page)),
                "closing another workbook removes only its own guide");
            await Tab(guide);
            await Click("#next");
            await Until("q('#weight') && !q('#weight').checked && !q('#match').checked && !q('#confirmStudy').checked",
                "method and design assumptions await explicit choices");
            await Click("#weight");
            await Click("[name='target'][value='ATT']");
            await Choose("#plan", Eligibility);
            await Click("#confirmStudy");
            await Click("#next");
            await Click("#allLinear");
            await Click("#next");
            await Click("#tab1");
            await Until("q('#accept') && !q('#accept').checked", "weighting review requires deliberate acceptance");
            Check(await Js("return !document.body.innerText.includes('1,214.07')") == "true", "effect withheld during design review");
            var (result, design) = await Report(false);
            await Wait(() => Task.FromResult(result.LearningReport.HelpContext == HelpTopic), "report associates the new result with the chapter");
            result.ShowHelp();
            await VerifyHelp(result, "Report context help");
            Check(!design.GetRawText().Contains("NSW1") && !design.GetRawText().Contains("9930.046") && !design.GetRawText().Contains("Unemployed"),
                "design record contains pointers without sample values or the typed note");
            await Tab(guide);
            await Until("q('#accept') && !q('#accept').checked", "return to existing reviewed design without reset");
            var (appended, record) = await Report(true);
            Check(appended == result && main.MdiChildren.OfType<frmReportWebView>().Count() == 1, "new result appends to same ordinary report");
            Check(!main.MdiChildren.OfType<frmScript>().Any(), "both reports produced without R");
            if (continueInR) await ContinueInR(main, appended, record, 0);

            await Tab(guide);
            await Click("nav [data-step='2']");
            await Click("#match");
            await ExplicitCheck("[name='target'][value='ATT']");
            await ExplicitCheck("#confirmStudy");
            await Click("#next");
            await Until("q('#order')?.value==='' && !q('#noCaliper').checked && !q('#useCaliper').checked",
                "no matching order or distance assumption supplied");
            await Choose("#order", "largest");
            await Click("#noCaliper");
            if (await Js("return !!q('#allLinear') && !q('#allLinear').disabled") == "true") await Click("#allLinear");
            await Click("#next");
            await Click("#tab4");
            await Until("document.querySelector('main').innerText.includes('185')", "matched pairs shown");
            main.Size = new Size(930, 680);
            await Task.Delay(150);
            await Until("document.body.scrollWidth<=innerWidth+1 && q('#tab4')", "resized tab keeps its matching design");
            main.Size = originalSize;
            await Tab(grid);
            view.WithLock(() => { view.ActiveWorksheet = otherSheet; });
            await Tab(guide);
            await Until("q('#tab4') && q('#source').innerText.includes('Regression')", "switching worksheet does not rebind the guide");
            await Click("#tab1");
            await Until("q('#accept') && !q('#accept').checked", "matching requires a separate review");
            var (mReport, mDesign) = await Report(false, 185);
            Check(mReport == result && !mDesign.GetRawText().Contains("9930.046"), "matched design joins original report and no outcome data are included");
            await Tab(guide);
            var (full, match) = await Report(true, 185);
            Check(full == result && view.WithLock(() => view.ActiveWorksheet) == otherSheet,
                "matched analysis still uses Regression without moving the worksheet");
            if (continueInR) await ContinueInR(main, full, match, 185);

            await Tab(guide);
            await Click("nav [data-step='3']");
            await Click("#useCaliper");
            await Until("q('#caliper')?.value===''", "no caliper width supplied");
            await Choose("#caliper", "0.2");
            await Click("#next");
            await Click("#tab4");
            await Until("document.querySelector('main').innerText.includes('117')", "caliper restricts sample to 117 pairs");
            await Click("#tab1");
            await Until("q('#accept') && !q('#accept').checked", "changing caliper resets approval");
            var (caliperReport, caliper) = await Report(true, 117);
            if (continueInR) await ContinueInR(main, caliperReport, caliper, 117);
            Check(grid.IsDistributedExample && !grid.Dirty && original.SequenceEqual(File.ReadAllBytes(DistributedExample.BundledPath)),
                "all designs and regressions leave the Example workbook unchanged");
            await Tab(guide);
            int printRequests = 0;
            Task PrintPreview() { printRequests++; return Task.CompletedTask; }
            await guide.PrintStep(PrintPreview);
            Check(printRequests == 1, "a reviewed current step can open the print preview");
            await PrintedFooter(browser.CoreWebView2, "the guide");
            await PrintedFooter(result.LearningReport.Browser.CoreWebView2, "a report", file => result.LearningReport.SaveAsync(file, "Report", "pdf"));
            using (var window = new Form { Size = new Size(1000, 800), ShowInTaskbar = false })
            using (var helpPage = new HelpView(new HelpCatalog(SDConfiguration.HelpDirectory)) { Dock = DockStyle.Fill })
            {
                window.Controls.Add(helpPage);
                window.Show();
                await helpPage.Ready;
                var loaded = new TaskCompletionSource();
                helpPage.Browser.CoreWebView2.NavigationCompleted += (_, _) => { if (helpPage.Browser.CoreWebView2.Source == Chapter) loaded.TrySetResult(); };
                helpPage.ShowTopic(HelpTopic.ToString());
                await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
                await PrintedFooter(helpPage.Browser.CoreWebView2, "a Help page", fromTheStart: true);
            }
            await Tab(grid);
            view.WithLock(() => { view.ActiveWorksheet = reg; reg.Cells["CK2"].Value = 38.0; });
            guide.Activate();
            Check(main.ActiveMdiChild == guide, "guide active before its queued source check");
            await guide.PrintStep(PrintPreview);
            Check(printRequests == 1, "an edit blocks print even before the queued source check");
            await Tab(guide);
            await Until("q('#reload') && !q('#reload').disabled", "editing worksheet marks existing analysis stale");
            Check(await Js("return document.body.innerText.includes('The worksheet has changed. Reload the data and review your design again.')") == "true",
                "the guide says that the worksheet has changed and what to do");
            Check(await Js("return !q('#run') || q('#run').disabled || q('#run').closest('[inert]')!=null") == "true", "stale regression cannot run");
            Check(await Js("return !q('#editScript') || q('#editScript').disabled || q('#editScript').closest('[inert]')!=null") == "true",
                "a stale design cannot open an outcome script");
            await guide.PrintStep(PrintPreview);
            Check(printRequests == 1, "a stale analysis cannot open the print preview");
            var stale = RScriptWriter.Write(match, Title, FrameReader.Read);
            Check(stale.DataUnavailable, "Continue in R refuses altered source columns");
            await Click("#reload");
            await Until("role('exposure')==='CJ' && !q('#run') && !q('#editScript') && !q('#reload')", "reload restarts review after an edit");
            await guide.PrintStep(PrintPreview);
            Check(printRequests == 2, "reloading the changed sheet restores printing of the new step");
            await Click("#close");
            await Wait(() => Task.FromResult(guide.IsDisposed && !tabs.TabPages.Contains(page) && main.MdiChildren.OfType<frmPropensity>().Count() == 0),
                "Close removes just the guide");
            Check(!grid.IsDisposed && !result.IsDisposed, "workbook and normal report stay open");
            await Tab(grid);
            view.WithLock(() => reg.Cells["CI1:CR615"].Select());
            await Open();
            guide = (frmPropensity)main.ActiveMdiChild;
            browser = (WebView2)guide.Controls["browser"];
            await Until("q('#pool') && " + emptyRoles, "new analysis ignores existing worksheet selection and previous assignments");
            await Click("#close");
            await Wait(() => Task.FromResult(guide.IsDisposed), "second analysis closes independently");
            // Only the copy in memory that the changed-worksheet check already edited is used.
            await Tab(grid);
            view.WithLock(() =>
            {
                reg.Cells["CK1"].EntireColumn.Hidden = true;
                reg.Cells["CJ1:CL1"].Select();
                reg.Cells["CY1"].Value = "Score";
                reg.Cells["CZ1"].Value = "Score";
                reg.Cells["CY2"].Value = 11.0;
                reg.Cells["CZ2"].Value = 22.0;
            });
            var hidden = PropensitySheet.Read(grid);
            Check(!hidden.columns.Any(c => c.letter is "CK" or "CX") && hidden.columns.Count(c => c.letter is "CJ" or "CL") == 2,
                "hidden baseline omitted from the list of selectable columns");
            await Open();
            guide = (frmPropensity)main.ActiveMdiChild;
            browser = (WebView2)guide.Controls["browser"];
            await Until("q('#pool') && " + emptyRoles, "hidden-column fixture starts unassigned");
            await Click("[data-role='baseline']");
            await Click("#useSelection");
            await Until("q('#notice').innerText.includes('Column CK is hidden or has no heading') && " + emptyRoles,
                "a hidden baseline between two valid headings rejects the entire selection");
            await Click("[data-role='baseline']");
            await Column("CZ");
            await Until("role('baseline')==='CZ'", "choose the second of two adjacent Score headings");
            // Simulate inserting a column. CZ is still called Score, but now holds the first measure.
            await Tab(grid);
            view.WithLock(() =>
            {
                reg.Cells["DA1"].Value = "Score";
                reg.Cells["DA2"].Value = 22.0;
                reg.Cells["CZ2"].Value = 11.0;
                reg.Cells["CY1"].Value = "New column";
                reg.Cells["CY2"].Value = 0.0;
            });
            await Tab(guide);
            await Click("#reload");
            await Until("q('#pool') && q('#notice').innerText.includes('duplicated') && " + emptyRoles,
                "reload rejects ambiguous column identity even when letter and heading still match");
            await Click("[data-role='baseline']");
            await Column("DA");
            await Until("role('baseline')==='DA'", "the intended column can be explicitly reselected after the move");
            await Click("#close");
            Check(original.SequenceEqual(File.ReadAllBytes(DistributedExample.BundledPath)), "column tests leave the bundled Example unchanged");
        }
        catch
        {
            if (!guide.IsDisposed && browser.CoreWebView2 != null)
            {
                try { Console.WriteLine("Current analysis " + await Js("return document.body.innerText.slice(-1250)")); }
                catch { }
            }
            throw;
        }
    }

    private static async Task<JsonElement> VerifyReport(frmReportWebView report, int sections, bool effect, int pairs)
    {
        var view = report.LearningReport;
        await view.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        Check(report.Dirty && view.SectionsWithPending == sections, "report holds " + sections + " unsaved section(s)");
        var current = await view.CurrentResultAsync();
        string id = current.GetProperty("resultId").GetString();
        Check(current.GetProperty("operation").GetString() == "PropensityMatchedAnalysis" &&
              current.GetProperty("title").GetString() == Title && current.GetProperty("hasRecord").GetBoolean(),
              "current report result has the analysis name, title and run record");
        var record = (await view.RecordAsync(id)).GetProperty("record");
        Check(record.GetProperty("title").GetString() == Title, "run record uses the current command title");
        var parameters = record.GetProperty("parameters");
        var frame = record.GetProperty("inputs")[0];
        Check(parameters.GetProperty("target").GetString() == "ATT" &&
              parameters.GetProperty("includeEffect").GetBoolean() == effect &&
              parameters.GetProperty("exposure").GetString() == "CJ", "expected population, treatment and outcome-release choice");
        Check(parameters.GetProperty("vars").GetArrayLength() == 7 && parameters.GetProperty("rows").GetArrayLength() == 614,
            "seven reviewed baseline variables and 614 aligned rows retained");
        var paired = parameters.TryGetProperty("matching", out var matching) && matching.ValueKind == JsonValueKind.Object;
        Check(paired == (pairs != 0), "report records the assigned design method");
        if (paired)
        {
            var links = matching.GetProperty("pairs");
            Check(links.GetArrayLength() == pairs && links.EnumerateArray().All(pair => pair.GetArrayLength() == 2 &&
                pair[0].GetInt32() is >= 0 and < 185 && pair[1].GetInt32() is >= 185 and < 614) &&
                links.EnumerateArray().SelectMany(pair => pair.EnumerateArray()).Select(index => index.GetInt32()).Distinct().Count() == 2 * pairs,
                "one treated and one control per pair, no repeated person in " + pairs + " pairs");
            Check(matching.GetProperty("order").GetString() == "largest" &&
                (pairs == 185 ? matching.GetProperty("caliper").ValueKind == JsonValueKind.Null : matching.GetProperty("caliper").GetDouble() == .2),
                "matching order and caliper recorded");
            // The pairs are MatchIt's own, as recorded for the engine tests beside this program.
            var reference = ReferencePairs("largest", pairs != 185);
            Check(links.EnumerateArray().Select(pair => (pair[0].GetInt32(), pair[1].GetInt32()))
                .SequenceEqual(reference.Select(pair => (pair[0], pair[1]))), "the " + pairs + " pairs are the ones MatchIt chooses");
        }
        Check(frame.GetProperty("sheet").GetString() == "Regression" &&
            frame.GetProperty("columns").GetArrayLength() == (effect ? 9 : 8),
            effect ? "approved outcome included" : "design-only result excludes the outcome pointer");
        Check((await view.ContinueInRTextAsync(id, true)) == "Continue in &R", "standard Continue in R recipe recognised");

        string entry = JsonSerializer.Serialize("result-" + id);
        async Task<string> Js(string code) => await view.Browser.CoreWebView2.ExecuteScriptAsync(
            "(()=>{const e=document.getElementById(" + entry + ");" + code + "})()");
        Check(await Js("return e.querySelector('h1')?.innerText.trim()==='Propensity Scores and Regression'") == "true",
            "visible report title");
        Check(await Js("return !!e.querySelector('table') && !!e.querySelector('svg')") == "true",
            "tables and SVG diagnostics survive report import");
        var text = JsonSerializer.Deserialize<string>(await Js("return e.innerText"));
        Check(text.Contains("614") && text.Contains("185") && text.Contains("429"), "visible cohort and treatment counts");
        Check(text.Contains(Eligibility), "the note on eligibility, timing and follow-up reaches the report as the text that was typed");
        string numbers = text.Replace(",", "").Replace("−", "-").Replace(" ", "").Replace("\u00A0", "");
        var (contrast, lo, hi) = pairs switch
        {
            185 => ("894.37", "-495.12", "2283.86"),
            117 => ("1770.60", "-56.03", "3597.23"),
            _ => ("1214.07", "-350.28", "2778.43")
        };
        string suffix = pairs == 0 ? "" : "-" + pairs;
        File.WriteAllText(Path.Combine(scratch, (effect ? "result" : "design") + suffix + ".txt"), text);
        File.WriteAllText(Path.Combine(scratch, (effect ? "result" : "design") + suffix + ".json"), record.GetRawText());
        Check(numbers.Contains(contrast) == effect, effect ? "treatment contrast shown " + contrast : "design report withholds treatment contrast");
        if (effect)
            Check(numbers.Contains("95%") && numbers.Contains(lo) && numbers.Contains(hi), "95% interval on income scale");
        Check(await Js("return e.querySelectorAll('button.report-controls.report-chart-resize').length>=3") == "true", "three adjustable report charts");
        Check(await Js("return !e.querySelector('script,iframe,input,button:not(.report-controls.report-chart-resize),[onclick],[onerror]')") == "true", "no analysis controls or scripts imported");
        return record;
    }

    private static async Task ContinueInR(frmMain main, frmReportWebView report, JsonElement record, int pairs)
    {
        var view = report.LearningReport;
        var expected = RScriptWriter.Write(record, Title, FrameReader.Read);
        Check(expected.HasRecipe && !expected.DataUnavailable && expected.Text.Contains("d <- data.frame("),
            "recipe can read the original unsaved example workbook");
        const string query = "document.querySelector('[data-host-command=r]')";
        await Wait(async () => await view.Browser.CoreWebView2.ExecuteScriptAsync("!!" + query + " && !" + query + ".disabled") == "true",
            "ordinary report R toolbar button enabled");
        int previous = main.MdiChildren.OfType<frmScript>().Count();
        await view.Browser.CoreWebView2.ExecuteScriptAsync(query + ".click()");
        await Wait(() => Task.FromResult(main.ActiveMdiChild is frmScript), "explicit toolbar gesture opens R");
        var script = (frmScript)main.ActiveMdiChild;
        Check(main.MdiChildren.OfType<frmScript>().Count() == previous + 1, "one additional R script opened");
        await script.InteractiveConsole.Ready.WaitAsync(TimeSpan.FromSeconds(30));
        await script.InteractiveConsole.GetScriptAsync();
        var source = script.LearningScript;
        File.WriteAllText(Path.Combine(scratch, pairs == 0 ? "user-generated.R" : "user-generated-" + pairs + ".R"), source, new UTF8Encoding(false, true));
        static string Normal(string text) => text.ReplaceLineEndings("\n").TrimEnd();
        Check(Normal(source) == Normal(expected.Text), "visible script is the full generated analysis");
        Check(source.Contains("includeEffect <- TRUE") && !source.Contains("NSW1") &&
              (pairs == 0 ? source.Contains("lm(outcome ~ treated") && source.Contains("influence <-") :
                          source.Contains("matching <- list(") && source.Contains("Paired mean difference")),
              "editable analysis script, no ID values");
        string expectedText = pairs == 0 ? "Mean difference" : "Paired mean difference";
        try
        {
            await Wait(() => Task.FromResult(script.LearningOutput.Contains(expectedText) && !script.LearningRunning),
                "R script finished in the ordinary StatsDirect console", 90);
            var (contrast, hi) = pairs switch { 185 => ("894", "2283"), 117 => ("1770", "3597"), _ => ("1214", "2778") };
            Check(script.LearningOutput.Contains(contrast) && script.LearningOutput.Contains(hi), "ordinary console agrees on contrast and interval");
        }
        finally
        {
            File.WriteAllText(Path.Combine(scratch, "console-" + pairs + ".txt"), script.LearningOutput);
        }
    }
}

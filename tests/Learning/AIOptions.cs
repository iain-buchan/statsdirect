using StatsDirect.Calculator;
using StatsDirect.UI;
using StatsDirect.UI.Learning;
using StatsDirect.UI.ToolWindows;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Use my AI as people meet it: AI Options, the same words and account in every AI pane and on the Learning page, and what
/// happens to conversations, sharing and permissions when another account takes over. The provider and its accounts are mocks.
/// </summary>
internal static partial class Program
{
    private static async Task RunAIConnectionFixture(frmMain main)
    {
        await TestAIConnection();
        await TestAIOptions(main);
        await TestAIOptionsLoading(main);
        await TestReplyActivity(main);
        await TestModelsAndAllowance(main);
        await TestReasoningEffort(main);
        await TestConnectionAcrossPanes(main);
        await TestPanesStayInPlace(main);
        await TestAccountSwitch(main);
        await TestExampleAccountSwitch(main);
        await TestSignOutDuringReply(main, acknowledged: true);
        await TestSignOutDuringReply(main, acknowledged: false);
    }

    /// <summary>Waits for AI Options, which is modal, and works in it. Call it before the action that opens the window, and await it after.</summary>
    private static Task InAIOptions(Func<frmAIOptions, Task> use = null, int ms = 15000, string because = null) => InDialog(use, ms, because);
    /// <summary>The same for a dialog of any kind.</summary>
    private static async Task InDialog<T>(Func<T, Task> use = null, int ms = 15000, string because = null) where T : Form
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        T form;
        while ((form = Application.OpenForms.OfType<T>().FirstOrDefault(open => open.Visible)) == null)
        {
            if (DateTime.UtcNow > until) throw new Exception(typeof(T).Name + " did not open" + (because == null ? "." : ": " + because));
            await Task.Delay(30);
        }
        try { if (use != null) await use(form); }
        finally { if (!form.IsDisposed) form.Close(); }
    }
    private static T Part<T>(Control form, string name) where T : Control => (T)form.Controls.Find(name, true).Single();

    private static LearningService UseService(frmMain main, string folder, ChatGPTTutor tutor, List<Uri> pages)
    {
        var service = new LearningService(main, Path.Combine(root, folder), tutor) { OpenSignInPage = pages.Add };
        typeof(frmMain).GetField("learning", Members)!.SetValue(main, service);
        return service;
    }

    private static async Task TestAIOptions(frmMain main)
    {
        var provider = new MockProvider("ai-options");
        var level = AISecurityLevel.Unrestricted;
        var pages = new List<Uri>();
        using var tutor = provider.Start(() => level);
        using var service = UseService(main, "AI Options Learning", tutor, pages);
        try
        {
            var help = ((MenuStrip)Field(main, "mnuMain")).Items.OfType<ToolStripMenuItem>().Single(item => item.Text.Replace("&", "") == "Help").DropDownItems;
            Check(help.IndexOfKey("aiOptionsMenuItem") == help.IndexOfKey("learningOptionsMenuItem") + 1 && help["aiOptionsMenuItem"]!.Text.Replace("&", "") == "AI Options…",
                "Help offers AI Options… beside Learning Options…");
            Check(main.MdiChildren.Length == 0, "no document is open");
            var options = InAIOptions(async form =>
            {
                Button primary = Part<Button>(form, "aiPrimary"), secondary = Part<Button>(form, "aiSecondary"), close = Part<Button>(form, "aiClose");
                string Text(string name) => Part<Label>(form, name) is { Visible: true } label ? label.Text : "";
                // Nothing empty takes up room, and the buttons are alike.
                bool Tidy() => new[] { "aiAccount", "aiWorkspace", "aiRestriction", "aiConnection", "aiMessage", "aiGuidance" }.All(name => Part<Label>(form, name) is { Visible: false } or { Text.Length: > 0 })
                    && new[] { primary, secondary, close }.Where(button => button.Visible).Select(button => button.Height).Distinct().Count() == 1;
                // The window follows the connection: after a sign-in the account is read twice and shown once.
                async Task Shows(string account, string workspace, string first, string second, string because)
                {
                    bool Right() => Tidy() && Part<ComboBox>(form, "aiProvider").Text == "ChatGPT" && Text("aiAccount") == account && Text("aiWorkspace") == workspace
                        && (primary.Visible ? primary.Text.Replace("&", "") : "") == first && (secondary.Visible ? secondary.Text.Replace("&", "") : "") == second
                        && Text("aiConnection") == AIConnectionText.ConnectionHelp(tutor.State, tutor.Account)
                            + (tutor.Connected && tutor.LoginUrl != null ? " Finish signing in to the other account in your browser. Until then this account stays connected." : "");
                    for (int attempt = 0; attempt < 100 && !Right(); attempt++) await Task.Delay(30);
                    Check(Right(), because + " [" + string.Join(" | ", Text("aiAccount"), Text("aiWorkspace"), Text("aiConnection"), primary.Text, secondary.Text) + "]");
                }
                void Capture(string name) { using var image = new Bitmap(form.Width, form.Height); form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size)); image.Save(Path.Combine(artifacts, name + ".png")); }

                await Wait(() => tutor.Checked && primary.Enabled && form.ActiveControl == primary, "AI Options looks at the saved sign-in first, and then the keyboard is on the sign-in");
                await Shows("Not signed in", "", "Sign in to ChatGPT…", "", "it opens with no document and offers one sign-in");
                Check(form.AcceptButton == primary && form.CancelButton == close && Text("aiGuidance").Contains("No API key is needed."),
                    "Enter chooses the sign-in, Escape closes the window and no API key is asked for");
                Check(Text("aiGuidance").Contains("recent messages from the same conversation")
                    && Text("aiGuidance").Contains("automatically shares the unchanged public Example workbook, but asks before it first reads a report")
                    && !Text("aiGuidance").Contains(AIConnectionText.RestrictedSharing),
                    "AI Options explains both the public Example exception and separate consent for reports");
                Capture("ai-options-signed-out");

                // Two clicks, and two callers at once: one sign-in and one page.
                primary.PerformClick(); primary.PerformClick();
                var second = service.SignInAsync(form);
                await Wait(() => tutor.LoginUrl != null && primary.Enabled, "the sign-in page opens");
                await second;
                Check(pages.Count == 1 && provider.SignIns == 1, "two clicks and a second request open one sign-in page");
                await Shows("Finish signing in to ChatGPT in your browser", "", "Open sign-in page again", "Cancel sign-in", "while the browser is open it can be opened again or cancelled");
                primary.PerformClick();
                await Wait(() => pages.Count == 2 && primary.Enabled, "the same page opens again when the user asks for it");
                Check(pages[0] == pages[1] && provider.SignIns == 1, "without starting another sign-in");
                secondary.PerformClick();
                await Wait(() => tutor.LoginUrl == null && primary.Enabled, "Cancel ends the sign-in");
                await Shows("Not signed in", "", "Sign in to ChatGPT…", "", "and the first choice is back");
                primary.PerformClick();
                await Wait(() => tutor.LoginUrl != null && primary.Enabled, "another sign-in starts");
                provider.Set("login", Ada);
                await Wait(() => tutor.Connected, "the browser finishes");
                await Shows("ada@example.invalid", "Example University", "Switch account…", "Sign out", "the provider, the account and its workspace are shown");
                Check(form.AcceptButton == close && pages.Count == 3 && provider.SignIns == 2, "with an account connected, Enter closes the window");
                Capture("ai-options-connected");

                provider.Set("login", null);
                primary.PerformClick();
                await Wait(() => tutor.LoginUrl != null && primary.Enabled, "switching account opens a sign-in");
                await Shows("ada@example.invalid", "Example University", "Open sign-in page again", "Cancel sign-in", "the present account stays until the other one is signed in");
                Capture("ai-options-switching");
                provider.Set("login", Ben);
                await Wait(() => tutor.Account?.Email == Ben.Email, "the other account takes over");
                await Shows("ben@example.invalid", "Example University", "Switch account…", "Sign out", "and is shown");
                secondary.PerformClick();
                await Wait(() => tutor.State == AIConnectionState.SignedOut && primary.Enabled, "signing out from AI Options");
                await Shows("Not signed in", "", "Sign in to ChatGPT…", "", "leaves nobody connected");
                Check(Text("aiMessage") == "Signed out of ChatGPT" && provider.Requests("account/logout") == 1, "and says so");
                Check(Part<Label>(form, "aiMessage").ForeColor != frmAIOptions.FailedAction, "in the ordinary colour, because nothing failed");

                provider.Saved = Ada with { Email = null, WorkspaceName = null };
                provider.Set("read", "unreachable");
                await service.CheckConnectionAsync();
                await Shows("Unable to connect", "", "Retry", "Sign in again…", "when ChatGPT cannot be reached, Retry comes before another sign-in");
                Check(!Part<ProgressBar>(form, "aiProgress").Visible && Text("aiMessage") == "", "an unreachable account stops the indicator and explains Retry only once");
                Capture("ai-options-offline");
                primary.PerformClick();
                await Wait(() => tutor.State == AIConnectionState.Offline && primary.Enabled, "Retry looks again");
                Check(pages.Count == 4 && provider.SignIns == 3, "without opening the browser");
                provider.Set("read", null);
                primary.PerformClick();
                await Wait(() => tutor.Connected && primary.Enabled, "and connects when it can");
                await Shows("Account details unavailable.", "", "Switch account…", "Sign out", "an account without a name says that its details are unavailable");

                level = AISecurityLevel.DataSharingRestricted;
                form.UpdateConnection();
                Check(Text("aiRestriction") == ChatGPTTutor.DataSharingPolicyMessage && primary.Visible && secondary.Visible, "a data-sharing restriction is shown and the account can still be managed");
                Check(Text("aiGuidance").Contains(AIConnectionText.RestrictedSharing) && !Text("aiGuidance").Contains("recent messages")
                    && !Text("aiGuidance").Contains("automatically shares"), "restricted sharing replaces the ordinary description in AI Options");
                Capture("ai-options-sharing-restricted");
                level = AISecurityLevel.AIRestricted;
                form.UpdateConnection();
                Check(Tidy() && Text("aiConnection") == "" && Text("aiRestriction") == ChatGPTTutor.PolicyMessage && !primary.Visible && !secondary.Visible && close.Visible && Text("aiGuidance") == "" && Text("aiAccount") == "Not connected",
                    "when the organisation restricts AI, the window says so and offers no connection");
                Capture("ai-options-restricted");
            });
            help["aiOptionsMenuItem"]!.PerformClick();
            await options;
            // The menu uses BeginInvoke and ShowDialog. Do not let the next shortcut find a form still closing,
            // leaving a queued menu command to open AI Options on the following test's account.
            await Wait(OptionsClosed, "the first AI Options dialog has closed");
            static bool OptionsClosed() => !Application.OpenForms.OfType<frmAIOptions>().Any();
            Check(provider.Questions == 0 && main.MdiChildren.Length == 0, "nothing was sent and no document was opened");

            level = AISecurityLevel.Unrestricted;
            var workbook = (frmSpreadsheetGear)main.CreateGrid("Keep this workbook open");
            try
            {
                foreach (var key in new[] { Keys.W, Keys.F4 })
                {
                    workbook.Activate();
                    var shortcut = InAIOptions(async form =>
                    {
                        Check(form.Modal && main.ActiveMdiChild == workbook, "AI Options is modal over the active workbook");
                        TestCloseShortcut(Part<Button>(form, "aiClose"), key);
                        await Task.Yield();
                    });
                    help["aiOptionsMenuItem"]!.PerformClick();
                    await shortcut;
                    await Wait(OptionsClosed, "the shortcut closes its own AI Options dialog");
                    Check(!workbook.IsDisposed && main.MdiChildren.Contains(workbook), "Ctrl+" + key + " in AI Options leaves the workbook open");
                }
            }
            finally { if (!workbook.IsDisposed) CloseTestDocument(workbook); }
        }
        finally { typeof(frmMain).GetField("learning", Members)!.SetValue(main, null); }
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    /// <summary>The notes that are up on this program's controls, by their text.</summary>
    private static string[] VisibleNotes()
    {
        var notes = new List<string>();
        EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
        {
            var kind = new StringBuilder(64);
            var text = new StringBuilder(1024);
            GetClassName(window, kind, kind.Capacity);
            if (kind.ToString().Contains("tooltips_class32", StringComparison.OrdinalIgnoreCase) && IsWindowVisible(window)) { GetWindowText(window, text, text.Capacity); notes.Add(text.ToString()); }
            return true;
        }, IntPtr.Zero);
        return [.. notes];
    }

    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);
    /// <summary>Moves to a control as the Tab key does, for this thread only. A control's note is shown to the keyboard only then.</summary>
    private static void TabTo(Control control)
    {
        var keys = new byte[256];
        GetKeyboardState(keys);
        byte tab = keys[(int)Keys.Tab];
        keys[(int)Keys.Tab] = 0x80; SetKeyboardState(keys);
        try { control.Focus(); }
        finally { keys[(int)Keys.Tab] = tab; SetKeyboardState(keys); }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendDialogMessage(IntPtr window, int message, IntPtr key, IntPtr flags);

    // Process the shortcut synchronously on this UI thread. Posting the key and waiting for the
    // next message can reset the synthetic Ctrl state before WinForms gets the shortcut.
    private static void TestCloseShortcut(Button close, Keys key)
    {
        close.Focus();
        var original = new byte[256];
        if (!GetKeyboardState(original)) throw new InvalidOperationException("Cannot read the test thread's keyboard state.");
        // Simulate only this shortcut on the fixture thread, regardless of other modifier keys.
        var keys = new byte[256];
        keys[(int)Keys.LControlKey] = keys[(int)Keys.ControlKey] = 0x80;
        try
        {
            var message = System.Windows.Forms.Message.Create(close.Handle, 0x0100 /* WM_KEYDOWN */, (IntPtr)key, (IntPtr)1);
            if (!SetKeyboardState(keys) || Control.ModifierKeys != Keys.Control)
                throw new InvalidOperationException("Cannot set Ctrl on the AI Options thread.");
            if (!Application.FilterMessage(ref message)
                && close.PreProcessControlMessage(ref message) != PreProcessControlState.MessageProcessed)
                SendDialogMessage(message.HWnd, message.Msg, message.WParam, message.LParam);
        }
        finally { SetKeyboardState(original); }
    }

    /// <summary>
    /// AI Options and About are about StatsDirect itself, so AI Assist and Calculator stay where they are while one is open.
    /// Beside any other dialog they move out, so that they can be used with it.
    /// </summary>
    private static async Task TestPanesStayInPlace(frmMain main)
    {
        var provider = new MockProvider("panes-in-place") { Saved = Ada };
        using var tutor = provider.Start();
        using var service = UseService(main, "Panes In Place Learning", tutor, new List<Uri>());
        var grid = (frmSpreadsheetGear)main.CreateGrid("Panes in place");
        var calculator = (CalculatorService)Field(SdApplication.SoleInstance, "calculator");
        try
        {
            service.ShowWorksheetAI(grid);
            SdApplication.SoleInstance.ShowCalculator();
            var pane = (ScriptAIPane)Field(service, "ai");
            var more = (ToolStripMenuItem)Field(pane, "connection");
            var assist = (ToolPaneSession)Field(pane, "session");
            ToolPaneSession[] tools = [assist, calculator.Session];
            await Wait(() => tutor.Connected && tools.All(tool => tool.IsDocked), "AI Assist and Calculator are docked");
            int moves = 0;
            foreach (var tool in tools) tool.View.ParentChanged += (_, _) => moves++;
            var help = ((MenuStrip)Field(main, "mnuMain")).Items.OfType<ToolStripMenuItem>().Single(item => item.Text.Replace("&", "") == "Help").DropDownItems;

            // A pane moves when StatsDirect is next idle. The delays leave time for that while the dialog is open and after it closes.
            async Task StaysInPlace<T>(Action open, string name) where T : Form
            {
                await Task.Delay(50);
                moves = 0;
                var dialog = InDialog<T>(async form =>
                {
                    await Task.Delay(200);
                    Check(form.Modal && moves == 0 && tools.All(tool => tool.IsDocked && !tool.IsTemporary), "AI Assist and Calculator stay docked while " + name + " is open");
                });
                open();
                await dialog;
                await Task.Delay(200);
                Check(moves == 0 && tools.All(tool => tool.IsDocked), "and nothing moves when " + name + " closes");
            }
            await StaysInPlace<frmAIOptions>(() => more.PerformClick(), "AI Options, from More in the pane,");
            await StaysInPlace<frmAIOptions>(() => help["aiOptionsMenuItem"]!.PerformClick(), "AI Options, from the Help menu,");
            await StaysInPlace<frmAbout>(() => help["aboutsStatsDirectToolStripMenuItem"]!.PerformClick(), "About");

            // Beside an ordinary dialog both move out. AI Options can be opened from the pane there too.
            var paste = InDialog<frmPasteSpecial>(async form =>
            {
                await Wait(() => tools.All(tool => tool.IsTemporary && tool.Window?.Owner == form), "AI Assist and Calculator move out beside an ordinary dialog");
                var beside = assist.Window;
                Check(ReferenceEquals(beside.Icon, main.Icon), "a pane in its own window shows the StatsDirect icon");
                moves = 0;
                var inner = InAIOptions(_ => Task.Delay(200));
                more.PerformClick();
                await inner;
                await Task.Delay(200);
                Check(moves == 0 && ReferenceEquals(assist.Window, beside) && beside.Owner == form && IsWindowEnabled(beside.Handle), "AI Options opened from there leaves them beside that dialog");
            });
            using (var form = new frmPasteSpecial()) form.ShowDialog(main);
            await paste;
            await Wait(() => tools.All(tool => tool.IsDocked && !tool.IsTemporary), "and both dock again when the ordinary dialog closes");

            await assist.ToggleModeAsync();
            var own = assist.Window;
            Check(own is { Visible: true } && own.Owner == main, "the user pops out AI Assist");
            await Task.Delay(50);
            moves = 0;
            var options = InAIOptions(async form =>
            {
                await Task.Delay(200);
                Check(moves == 0 && ReferenceEquals(assist.Window, own) && own.Owner == main && InFrontOf(form, own), "AI Options opens in front of a popped-out AI Assist, which stays as it was");
            });
            more.PerformClick();
            await options;
            await Task.Delay(200);
            Check(moves == 0 && ReferenceEquals(assist.Window, own) && IsWindowEnabled(own.Handle), "and can be used again when AI Options closes");
            await assist.ToggleModeAsync();
            Check(assist.IsDocked, "Dock puts it back");
        }
        finally
        {
            calculator.Session?.Hide();
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
            CloseTestDocument(grid);
        }
    }

    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint relation);
    /// <summary>Whether one window is above another on the screen.</summary>
    private static bool InFrontOf(Form front, Form behind)
    {
        for (var window = GetWindow(behind.Handle, 3 /* GW_HWNDPREV */); window != IntPtr.Zero; window = GetWindow(window, 3))
            if (window == front.Handle) return true;
        return false;
    }

    private static async Task TestConnectionAcrossPanes(frmMain main)
    {
        var provider = new MockProvider("ai-panes");
        var level = AISecurityLevel.Unrestricted;
        var pages = new List<Uri>();
        using var tutor = provider.Start(() => level);
        using var service = UseService(main, "AI Panes Learning", tutor, pages);
        var grid = (frmSpreadsheetGear)main.CreateGrid("Connection workbook");
        var script = service.OpenScript("x <- 1:3\n", "Connection script", false);
        var report = (frmReportWebView)main.CreateReport();
        try
        {
            await report.LearningReport.Ready.WaitAsync(TimeSpan.FromSeconds(40));
            service.Show(false);
            var learning = service.View;
            await learning.Ready.Task.WaitAsync(TimeSpan.FromSeconds(40));
            await JS(learning, "document.querySelector('[data-lesson=precision]').click()");
            service.ShowWorksheetAI(grid);
            var pane = (ScriptAIPane)Field(service, "ai");
            var view = (Control)Field(pane, "view");
            var session = (ToolPaneSession)Field(pane, "session");
            var more = (ToolStripMenuItem)Field(pane, "connection");
            string Status() => ((Label)Field(pane, "status")).Text;
            const string draft = "This draft stays in the box";
            async Task<JsonNode> Page() => await JS(learning, """
                ({send: send.textContent, sendOff: send.disabled, sendNote: document.getElementById(send.getAttribute('aria-describedby'))?.textContent,
                  button: settings.textContent, buttonOff: settings.disabled, buttonNote: document.getElementById(settings.getAttribute('aria-describedby'))?.textContent,
                  sharing: connectionPrivacy.textContent, draft: question.value})
                """);

            await Wait(() => tutor.Checked && tutor.State == AIConnectionState.SignedOut, "opening an assistant looks for a saved sign-in");
            await Task.Delay(150);   // and the page has heard the answer

            // The page's own words are the native ones, in every state a host can give it.
            var settings = new JsonObject { ["provider"] = new JsonObject { ["id"] = "chatgpt", ["name"] = "ChatGPT" } };
            foreach (var state in Enum.GetValues<AIConnectionState>())
                foreach (var account in state == AIConnectionState.Connected ? new AIAccount[] { new("ada@example.invalid", "Example University", "key"), new("ada@example.invalid", null, "key"), new(null, null, "key") } : [null])
                {
                    settings["state"] = AIConnectionText.ContractName(state);
                    settings["account"] = account == null ? null : new JsonObject { ["display"] = account.Email, ["workspace"] = account.Workspace };
                    settings["recipient"] = account?.Recipient;
                    settings["label"] = AIConnectionText.Label(state);
                    await learning.CallAsync("settings", settings.DeepClone());
                    var page = await Page();
                    string button = state == AIConnectionState.Connected ? "ChatGPT" : AIConnectionText.SendButton(state);
                    Check(page.S("send") == AIConnectionText.SendButton(state) && page.S("button") == button
                        && page.S("sendNote") == AIConnectionText.SendHelp(state, account) && page.S("buttonNote") == AIConnectionText.ConnectionHelp(state, account)
                        && page.B("sendOff") == state is AIConnectionState.Restoring or AIConnectionState.Disabled,
                        "the Learning page and the AI panes say the same for " + state + (account == null ? "" : " as " + (account.Name ?? "an account without a name")) + " [" + page.ToJsonString() + "]");
                }

            // The worksheet, script and report assistants and the Learning page, as the connection really changes.
            async Task CheckSurfaces(AIConnectionState state, string because)
            {
                await Wait(() => tutor.State == state, because);
                await learning.CallAsync("settings", service.Settings());
                var page = await Page();
                Check(page.S("send") == AIConnectionText.SendButton(state) && page.S("sendNote") == AIConnectionText.SendHelp(state, tutor.Account) && page.S("draft") == draft,
                    state + ": the Learning page shows it and keeps its draft");
                foreach (var (document, name) in new (StatsDirectForm, string)[] { (grid, "worksheet"), (script, "script"), (report, "report") })
                {
                    if (document is frmSpreadsheetGear workbook) service.ShowWorksheetAI(workbook);
                    else if (document is frmScript rScript) service.ShowScriptAI(rScript);
                    else service.ShowReportAI((frmReportWebView)document);
                    await Wait(() => tutor.State == state, state + ": opening the " + name + " assistant leaves the connection as it is");
                    if (name != "worksheet") pane.ShareScript.Checked = pane.ShareWorkbook.Checked = false;
                    if (pane.Composer.Text.Length == 0) pane.Composer.Text = draft;
                    Check(pane.Send.Text == AIConnectionText.SendButton(state) && pane.Send.AccessibleDescription == AIConnectionText.SendHelp(state, tutor.Account)
                        && more.AccessibleDescription == AIConnectionText.ConnectionHelp(state, tutor.Account) && more.Enabled && more.Text == "AI Options…"
                        && pane.Send.Enabled == state is not (AIConnectionState.Restoring or AIConnectionState.Disabled) && pane.Composer.Text == draft,
                        state + ": the " + name + " assistant shows it on Send and in More, and keeps its draft");
                    // Larger text is checked in the popped-out pane by WorksheetReplyLayout. Here a change of font would rescale the docked pane itself.
                    foreach (int width in new[] { 440, 330 })
                    {
                        session.DockHost.Panel.Width = width * view.DeviceDpi / 96;
                        await Task.Delay(30);
                        using (var image = new Bitmap(view.Width, view.Height))
                        {
                            view.DrawToBitmap(image, view.ClientRectangle);
                            if (width == 330) image.Save(Path.Combine(artifacts, "ai-pane-" + name + "-" + state + ".png"));
                        }
                        Rectangle Place(Control control) => control.RectangleToScreen(control.ClientRectangle);
                        Size needed = pane.Send.GetPreferredSize(Size.Empty), link = TextRenderer.MeasureText(pane.SharingOptions.Text, pane.SharingOptions.Font, new Size(pane.SharingOptions.Width, int.MaxValue), TextFormatFlags.WordBreak);
                        Check(pane.Send.Width >= needed.Width && pane.Send.Height >= needed.Height && pane.SharingOptions.Width >= link.Width && pane.SharingOptions.Height >= link.Height
                            && Place(view).Contains(Place(pane.Send)) && Place(view).Contains(Place(pane.SharingOptions)) && !Place(pane.Send).IntersectsWith(Place(pane.SharingOptions)),
                            state + ": Send and the sharing state show all their words in a " + name + " pane " + width + " wide (" + Place(view) + ", " + Place(pane.Send) + ", " + Place(pane.SharingOptions) + ")");
                    }
                }
            }
            await JS(learning, "question.value=" + JsonSerializer.Serialize(draft) + ";question.dispatchEvent(new Event('input'))");
            await CheckSurfaces(AIConnectionState.SignedOut, "nobody has signed in");
            Check(provider.SignIns == 0 && pages.Count == 0, "opening the Learning page and every assistant starts no sign-in");

            // Use my AI… opens AI Options from each place, and the draft is not a question yet.
            foreach (var (open, act, name) in new (Action, Func<Task>, string)[]
            {
                (() => service.ShowWorksheetAI(grid), () => { pane.Send.PerformClick(); return Task.CompletedTask; }, "the worksheet assistant's button"),
                (() => service.ShowScriptAI(script), () => { pane.ComposerKey(Keys.Enter); return Task.CompletedTask; }, "Enter in the script assistant"),
                (() => service.ShowReportAI(report), () => { more.PerformClick(); return Task.CompletedTask; }, "More in the report assistant"),
                (() => { }, () => JS(learning, "send.click()"), "the Learning page's button"),
                (() => { }, () => JS(learning, "settings.click()"), "the Learning page's heading")
            })
            {
                open();
                await Wait(() => tutor.State == AIConnectionState.SignedOut && pane.Send.Enabled, "the saved sign-in is looked at before " + name + " is used");
                await Task.Delay(100);
                var options = InAIOptions(because: name);
                await act();
                await options;
                await Wait(() => Field(service, "options") == null, name + " opens AI Options");
                Check(provider.SignIns == 0 && provider.Questions == 0 && pages.Count == 0 && (await Page()).S("draft") == draft, name + " sends nothing, signs nobody in and keeps the draft");
            }

            provider.Set("read", "hold");
            provider.Saved = Ada;
            var restoring = service.CheckConnectionAsync();
            await CheckSurfaces(AIConnectionState.Restoring, "the saved sign-in is being checked");
            int reads = provider.Requests("account/read");
            foreach (var _ in Enumerable.Range(0, 2)) { pane.Send.PerformClick(); pane.ComposerKey(Keys.Enter); await JS(learning, "send.click();settings.click();document.querySelector('[data-prompt]')?.click()"); }
            await Task.Delay(300);
            Check(provider.Requests("account/read") == reads && provider.Questions == 0 && provider.SignIns == 0 && !Application.OpenForms.OfType<frmAIOptions>().Any(),
                "clicks, Enter and suggested questions start nothing more while the sign-in is checked");
            provider.Set("read", "unreachable");
            await restoring;
            await CheckSurfaces(AIConnectionState.Offline, "ChatGPT cannot be reached");
            Check(Status() == AIConnectionText.Offline, "the assistant says why, once");
            var offline = InAIOptions();
            pane.Send.PerformClick();
            await offline;
            Check(provider.SignIns == 0, "Retry that still cannot connect opens AI Options, not the browser");
            provider.Set("read", null);
            pane.Send.PerformClick();
            await CheckSurfaces(AIConnectionState.Connected, "Retry connects when ChatGPT can be reached");
            await Task.Delay(300);
            Check(provider.Questions == 0 && provider.SignIns == 0 && Status() == "" && !Application.OpenForms.OfType<frmAIOptions>().Any(), "connecting sends none of the drafts and opens no window");

            // Hover is the usual note. The keyboard gets the same one.
            service.ShowReportAI(report);
            view.FindForm()!.Activate();
            ((ToolTip)Field(pane, "detail")).ShowAlways = true;   // Windows otherwise holds notes back here, because a test window is never in front
            pane.Composer.Focus();
            await Task.Delay(100);
            string note = AIConnectionText.SendHelp(AIConnectionState.Connected, tutor.Account);
            Check(!VisibleNotes().Contains(note), "no note is up while the keyboard is in the question box");
            TabTo(pane.Send);
            await Wait(() => VisibleNotes().Contains(note), "Tab to Send in an assistant shows the provider and the account, as hovering does");
            learning.Activate();
            string shown = "";
            for (int attempt = 0; attempt < 40 && shown != "\"visible\""; attempt++)   // a page that is not in front shows no focus
            {
                learning.Browser.Focus();
                await Task.Delay(50);
                shown = await learning.Browser.CoreWebView2.ExecuteScriptAsync("send.focus({focusVisible:true});getComputedStyle(sendHelp).visibility");
            }
            Check(shown == "\"visible\"" && (await JS(learning, "send.blur();getComputedStyle(sendHelp).visibility")).GetValue<string>() == "hidden", "the Learning page shows the note on Send on keyboard focus and puts it away afterwards");
            await JS(learning, "settings.focus({focusVisible:true})");
            await Task.Delay(100);
            using (var image = File.Create(Path.Combine(artifacts, "ai-learning-connected.png")))
                await learning.Browser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, image);
            var usual = main.Size;
            main.Size = main.MinimumSize;
            await Task.Delay(300);
            foreach (string button in new[] { "settings", "send" })
            {
                learning.Browser.Focus();
                var geometry = await JS(learning, $$"""
                    (()=>{
                      const button=document.getElementById('{{button}}'),tip=document.getElementById(button.getAttribute('aria-describedby'));
                      button.focus({focusVisible:true});
                      button.scrollIntoView({block:'center',inline:'nearest'});
                      const text=document.createRange(); text.selectNodeContents(tip);
                      const root=document.documentElement;
                      const fits=r=>r.width>0&&r.height>0&&r.left>=-1&&r.right<=root.clientWidth+1&&r.top>=-1&&r.bottom<=root.clientHeight+1;
                      return {width:root.clientWidth,scrollWidth:root.scrollWidth,tip:tip.clientWidth,
                        inside:fits(button.getBoundingClientRect())&&fits(tip.getBoundingClientRect())&&fits(text.getBoundingClientRect())
                          &&root.scrollWidth<=root.clientWidth+1&&tip.scrollWidth<=tip.clientWidth+1};
                    })()
                    """);
                Check(geometry.B("inside"), "at minimum width beside the dock, " + button + " and its whole note fit " + geometry.ToJsonString());
            }
            foreach (var (name, size) in new[] { ("narrow", usual), ("wide", new Size(1250 * main.DeviceDpi / 96, 820 * main.DeviceDpi / 96)) })
            {
                main.Size = size;
                await Task.Delay(400);
                learning.Browser.Focus();
                await JS(learning, "send.focus({focusVisible:true});send.scrollIntoView({block:'center'})");
                await Task.Delay(150);
                var place = await JS(learning, "(()=>{const note=sendHelp.getBoundingClientRect(),chat=document.querySelector('.chat').getBoundingClientRect();return{page:innerWidth,note:note.width,inside:note.left>=chat.left&&note.right<=chat.right}})()");
                Check(place.B("inside") && place["note"]!.GetValue<double>() > 0, "in a " + name + " window the whole note beside Send is inside the conversation " + place.ToJsonString());
                using var image = File.Create(Path.Combine(artifacts, "ai-learning-send-" + name + ".png"));
                await learning.Browser.CoreWebView2.CapturePreviewAsync(Microsoft.Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, image);
            }
            main.Size = usual;
            await Task.Delay(200);

            // Popped out and as narrow as the window goes.
            service.ShowWorksheetAI(grid);
            await session.ToggleModeAsync();
            await Wait(() => session.Window is { Visible: true }, "the assistant pops out");
            session.Window.Size = session.Window.MinimumSize;
            await Task.Delay(60);
            Check(pane.Send.Text == "Send" && pane.Send.AccessibleDescription == note && pane.Send.Width >= pane.Send.GetPreferredSize(Size.Empty).Width
                && view.RectangleToScreen(view.ClientRectangle).Contains(pane.Send.RectangleToScreen(pane.Send.ClientRectangle)), "the popped-out assistant names the same account on Send");
            await session.ToggleModeAsync();

            level = AISecurityLevel.AIRestricted;
            pane.UpdateConnection();
            await CheckSurfaces(AIConnectionState.Disabled, "the organisation restricts AI");
            Check(provider.Questions == 0 && provider.SignIns == 0 && pages.Count == 0, "no state by itself signed in or sent anything");
        }
        finally
        {
            level = AISecurityLevel.Unrestricted;
            service.View?.Close();
            CloseTestDocument(report); await CloseTestScript(script); CloseTestDocument(grid);
            typeof(frmMain).GetField("learning", Members)!.SetValue(main, null);
        }
    }

    /// <summary>Closes a script and waits for its R session to end, which is when the window goes.</summary>
    private static async Task CloseTestScript(StatsDirectForm script)
    {
        CloseTestDocument(script);
        for (int attempt = 0; attempt < 300 && !script.IsDisposed; attempt++) await Task.Delay(50);
    }
}

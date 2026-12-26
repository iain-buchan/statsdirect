using System.Drawing;
using System.Text.Json.Nodes;
using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    /// <summary>The request for IT in AI Options: when Microsoft Copilot is listed for it, that it shows only while the picker
    /// shows Microsoft Copilot, what it holds, and that it changes nothing else.</summary>
    private static async Task TestCopilotRequest(frmMain main)
    {
        const string tenant = CopilotFixture.OrganisationTenant, client = CopilotFixture.OrganisationClient;
        AIProviderPolicy none = new(null, null, null), ready = new(null, tenant, client);
        const AISecurityLevel open = AISecurityLevel.Unrestricted, questions = AISecurityLevel.DataSharingRestricted, off = AISecurityLevel.AIRestricted;
        foreach (var (state, policy, level, workspace, expected) in new (string, AIProviderPolicy, AISecurityLevel, string, CopilotSetup)[]
        {
            ("nothing set up", none, open, null, CopilotSetup.Request),
            ("nothing set up, questions only", none, questions, null, CopilotSetup.Request),
            ("nothing set up, online AI off", none, off, null, CopilotSetup.None),
            ("a required ChatGPT workspace", none, questions, TrustWorkspace, CopilotSetup.None),
            ("ChatGPT required", new("ChatGPT", null, null), open, null, CopilotSetup.None),
            ("Claude required", new("Claude", null, null), open, null, CopilotSetup.None),
            ("Copilot set up", ready, open, null, CopilotSetup.None),
            ("Copilot set up and required", new("MicrosoftCopilot", tenant, client), open, null, CopilotSetup.None),
            ("no client ID", new(null, tenant, null), open, null, CopilotSetup.GuideOnly),
            ("no tenant ID", new(null, null, client), open, null, CopilotSetup.GuideOnly),
            ("a malformed ID", new(null, "contoso", client), open, null, CopilotSetup.GuideOnly),
            ("Copilot required without IDs", new("MicrosoftCopilot", null, null), open, null, CopilotSetup.GuideOnly),
            ("an unknown provider", new("Other", null, null), open, null, CopilotSetup.GuideOnly),
            ("a workspace that conflicts", new("MicrosoftCopilot", tenant, client), questions, TrustWorkspace, CopilotSetup.GuideOnly),
            ("a malformed ID, online AI off", new(null, "contoso", client), off, null, CopilotSetup.None)
        })
        {
            var fixture = new CopilotFixture("copilot-ask-" + state.Replace(' ', '-').Replace(",", "")) { Policy = policy, Level = level, Workspace = workspace };
            using var service = UseService(main, "Ask IT: " + state.Replace(",", ""), fixture.Start(), fixture.Pages);
            var options = InAIOptions(async form =>
            {
                await Wait(() => service.Tutor.Checked || service.Tutor.State == AIConnectionState.Disabled, "AI Options has checked the connection with " + state);
                var combo = Part<ComboBox>(form, "aiProvider");
                var block = Part<Control>(form, "aiCopilotRequest");
                bool ask = expected == CopilotSetup.Request;
                Check(!block.Visible && Part<Button>(form, "aiSetupGuide").Visible == (expected == CopilotSetup.GuideOnly)
                    && combo.Items.Contains(CopilotRequest.Title) == (service.Tutor.OffersCopilot || ask),
                    $"with {state} AI Options {(ask ? "lists Microsoft Copilot and keeps the request back until it is chosen" : expected == CopilotSetup.GuideOnly ? "offers the guide alone" : "offers neither the request nor the guide")}");
                SaveForm(form, "ai-options-ask-" + state.Replace(' ', '-').Replace(",", ""));
                if (ask)
                {
                    await Wait(() => combo.Enabled, "a provider can be chosen with " + state);
                    var inUse = service.Tutor.Provider; bool needs = service.Tutor.NeedsProviderChoice; string shown = combo.Text;
                    combo.SelectedIndex = combo.FindStringExact(CopilotRequest.Title);
                    Check(block.Visible && combo.Text == CopilotRequest.Title && service.Tutor.Provider == inUse && service.Tutor.NeedsProviderChoice == needs
                        && !Part<Button>(form, "aiPrimary").Visible && !Part<Label>(form, "aiAccount").Visible
                        && Part<Label>(form, "aiInUse").Text == CopilotRequest.StillUses(service.Tutor.ProviderName),
                        "with " + state + " choosing Microsoft Copilot shows the request in place of the account and sign-in, and changes no provider");
                    SaveForm(form, "ai-options-ask-chosen-" + state.Replace(' ', '-').Replace(",", ""));
                    combo.SelectedIndex = combo.FindStringExact(shown);
                    Check(!block.Visible && combo.Text == shown && service.Tutor.Provider == inUse && Part<Label>(form, "aiAccount").Visible && !Part<Label>(form, "aiInUse").Visible,
                        "with " + state + " choosing the provider in use again puts the request away");
                }
            });
            service.ShowAIOptions(main);
            await options;
            Check(fixture.Prompts.Count == 0 && fixture.Interactive == 0 && (fixture.Registration == null || policy.Provider == "MicrosoftCopilot"),
                "opening AI Options with " + state + " asks no question and opens no sign-in");
        }

        // The bundled page, opened by the real button beside the real window.
        var bundled = new CopilotFixture("copilot-ask-guide") { Policy = none };
        using (var service = UseService(main, "Ask IT: the guide", bundled.Start(), bundled.Pages))
        {
            string folder = StatsDirect.Configuration.SDConfiguration.HelpDirectory, page = File.ReadAllText(Path.Combine(folder, CopilotRequest.Guide.Replace('/', Path.DirectorySeparatorChar)));
            Check(page.Contains("Set up Microsoft Copilot for your organisation</h1>") && CopilotRequest.Body.Contains("“Set up Microsoft Copilot for your organisation”")
                && File.ReadAllText(Path.Combine(folder, "Data", "Alias.xml")).Contains("Name=\"COPILOT_SETUP\" Link=\"" + CopilotRequest.Guide + "\" ResolvedId=\"1406\""),
                "the request names the bundled Help page, which has its own context ID");
            var options = InAIOptions(async form =>
            {
                var combo = Part<ComboBox>(form, "aiProvider");
                await Wait(() => service.Tutor.Checked && combo.Enabled, "AI Options is ready for the guide");
                combo.SelectedIndex = combo.FindStringExact(CopilotRequest.Title);
                Part<Button>(form, "aiCopilotGuide").PerformClick();
                var help = (StatsDirect.UI.HtmlHelp.HelpService)Field(SdApplication.SoleInstance, "htmlHelp");
                string Address() => help.View?.Browser?.CoreWebView2?.Source ?? "";
                try
                {
                    await Wait(() => Address().Contains("copilot_setup.htm"), "the real button opens the setup guide");
                    // The address changes when the guide starts to load: wait for its heading before reading it (a slow runner read it too soon)
                    string heading = "";
                    for (int i = 0; i < 200 && !heading.Contains("Set up Microsoft Copilot for your organisation"); i++)
                    {
                        try { heading = await help.View.Browser.CoreWebView2.ExecuteScriptAsync("document.querySelector('h1')?.textContent.trim() ?? ''"); }
                        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException) { heading = ""; }
                        if (!heading.Contains("Set up Microsoft Copilot for your organisation")) await Task.Delay(50);
                    }
                    Check(form.Visible && help.IsVisible && StatsDirect.UI.HtmlHelp.HelpCatalog.IsLocal(Address()) && heading.Contains("Set up Microsoft Copilot for your organisation"),
                        $"the guide opens from the files on this computer, beside AI Options (AI Options shown {form.Visible}, Help shown {help.IsVisible}, address {Address()}, heading {heading})");
                }
                finally { help.Hide(); }
            });
            service.ShowAIOptions(main);
            await options;
        }

        var request = new CopilotFixture("copilot-ask") { Policy = none };
        request.ChatGPT.Saved = Ada;
        using (var service = UseService(main, "Ask IT", request.Start(), request.Pages))
        {
            var tutor = service.Tutor;
            var grid = (frmSpreadsheetGear)main.CreateGrid("TRE_PRIVATE_WORKBOOK");
            var drafts = new List<string>(); var copies = new List<string>(); var guides = new List<string>();
            bool mail = true, clipboard = true;
            service.OpenMailDraft = draft => { if (!mail) throw new System.ComponentModel.Win32Exception(1155); drafts.Add(draft); };
            service.CopyRequest = text => { if (!clipboard) throw new System.Runtime.InteropServices.ExternalException(); copies.Add(text); };
            service.OpenGuide = (owner, topic) => { if (owner is not frmAIOptions) throw new Exception("The guide opens beside AI Options."); guides.Add(topic); };
            try
            {
                grid.LoadLearningExample(new JsonArray(new JsonObject { ["title"] = "TRE_PRIVATE_COLUMN", ["values"] = new JsonArray(271828, 314159) }));
                await service.CheckConnectionAsync();
                var pane = await OpenWorksheetAssistant(main, service, grid);
                pane.ShareWorkbook.Checked = true; pane.Acknowledge.Checked = true;
                pane.Composer.Text = "TRE_PRIVATE_DRAFT";
                string State() => string.Join(" | ", tutor.Provider, tutor.Connected, tutor.Account?.Recipient, pane.ShareWorkbook.Checked,
                    pane.Acknowledge.Checked, service.Sharing.Accepts([grid.Id()]), service.Sharing.Revision, pane.Composer.Text);
                string before = State();
                Check(before.Contains("True | True | True") && before.EndsWith("TRE_PRIVATE_DRAFT", StringComparison.Ordinal), "a workbook is shared and a question drafted before AI Options opens");
                var first = InAIOptions(async form =>
                {
                    var combo = Part<ComboBox>(form, "aiProvider");
                    await Wait(() => tutor.Connected && combo.Enabled && !tutor.LoadingModels && !tutor.LoadingAllowance, "ChatGPT is connected when AI Options opens");
                    var block = Part<Control>(form, "aiCopilotRequest");
                    Button email = Part<Button>(form, "aiCopilotEmail"), copy = Part<Button>(form, "aiCopilotCopy"), guide = Part<Button>(form, "aiCopilotGuide");
                    Label status = Part<Label>(form, "aiCopilotStatus"), still = Part<Label>(form, "aiInUse"); var text = Part<TextBox>(form, "aiCopilotText");
                    var close = Part<Button>(form, "aiClose");
                    // Everything that belongs to the provider in use, then the captions of the rows that show.
                    string[] rest = ["aiAccount", "aiWorkspace", "aiRestriction", "aiModelStatus", "aiModel", "aiAllowance", "aiAdvanced", "aiEffort", "aiProgress", "aiModelNotice",
                        "aiConnection", "aiMessage", "aiGuidance", "aiPrimary", "aiSecondary", "aiSetupGuide"];
                    string Look() => string.Join(" ", rest.Where(name => Part<Control>(form, name).Visible))
                        + " | " + string.Join(" ", combo.Parent.Controls.OfType<Label>().Where(caption => caption.Visible && caption.Name.Length == 0).Select(caption => caption.Text));
                    int questions = request.ChatGPT.Questions, signIns = request.ChatGPT.SignIns, launches = request.ChatGPT.Launches, lines = request.ChatGPT.Lines.Length;
                    string under = Look(); int height = form.Height;
                    Check(!block.Visible && !still.Visible && combo.Text == "ChatGPT" && combo.Items.Contains(CopilotRequest.Title)
                        && new[] { "aiAccount", "aiGuidance", "aiPrimary", "aiSecondary" }.All(under.Contains) && under.Contains("| AI &provider Account"),
                        "under ChatGPT the window shows the ChatGPT account and no request for Microsoft Copilot: " + under);
                    combo.SelectedIndex = combo.FindStringExact(CopilotRequest.Title);
                    Check(block.Visible && combo.Text == CopilotRequest.Title && combo.Enabled && tutor.IsChatGPT && tutor.Connected,
                        "choosing Microsoft Copilot shows the request, and ChatGPT stays the provider and stays connected");
                    Check(block.AccessibilityObject.Role == AccessibleRole.Grouping && block.AccessibilityObject.Name == CopilotRequest.Title
                        && (email.Text, copy.Text, guide.Text) == ("&Email IT…", "Copy re&quest", "IT setup &guide")
                        && new[] { email, copy, guide }.All(button => button.TabStop && !string.IsNullOrEmpty(button.AccessibilityObject.Description)),
                        "the request is a named group of three described buttons");
                    Check(block.Top > combo.Top && still.Visible && still.Text == "Your AI provider is still ChatGPT. Choose it above to return to its account and settings."
                        && Look() == " | AI &provider" && close.Visible && form.AcceptButton == close && form.Height < height,
                        "the request stands below the picker in place of the account, the model and the sign-in buttons, and says which provider is still chosen: " + Look());
                    var reached = new List<Control>();
                    for (Control next = combo; reached.Count < 3; reached.Add(next)) next = form.GetNextControl(next, true) is var c && c is Button ? c : Skip(form, c);
                    Check(reached.SequenceEqual([email, copy, guide]), "Tab goes from the provider picker to the three buttons in order");
                    email.PerformClick();
                    Check(drafts.Count == 1 && !status.Visible, "Email IT opens one draft and claims nothing about it");
                    copy.PerformClick();
                    Check(copies.Count == 1 && status.Visible && status.Text == "Request copied" && !text.Visible, "Copy request confirms the copy");
                    guide.PerformClick();
                    Check(guides.SequenceEqual(["basics/copilot_setup.htm"]), "IT setup guide opens the Help topic");
                    SaveForm(form, "ai-options-ask-copied");
                    mail = false; email.PerformClick();
                    Check(drafts.Count == 1 && status.Text == "Couldn’t open your email app. Use Copy request to paste this into a support ticket.", "without an email program the request can still be copied");
                    clipboard = false; copy.PerformClick();
                    Check(copies.Count == 1 && text.Visible && text.ReadOnly && text.Text == CopilotRequest.Text && text.AccessibilityObject.Name == "Request to IT"
                        && status.Text == "Couldn’t copy the request. Select the text below for your support ticket.", "without the clipboard the request is shown to select");
                    SaveForm(form, "ai-options-ask-blocked");
                    clipboard = mail = true; copy.PerformClick();
                    Check(copies.Count == 2 && !text.Visible && status.Text == "Request copied", "a later copy puts the text away again");
                    Check((request.ChatGPT.Questions, request.ChatGPT.SignIns, request.ChatGPT.Launches, request.ChatGPT.Lines.Length) == (questions, signIns, launches, lines)
                        && request.Prompts.Count == 0 && request.Pages.Count == 0 && request.Registration == null, "the request makes no call to any provider");
                    combo.SelectedIndex = combo.FindStringExact("ChatGPT");
                    Check(!block.Visible && !still.Visible && combo.Text == "ChatGPT" && Look() == under && form.Height == height && tutor.IsChatGPT && tutor.Connected
                        && (request.ChatGPT.Questions, request.ChatGPT.SignIns, request.ChatGPT.Launches, request.ChatGPT.Lines.Length) == (questions, signIns, launches, lines),
                        "choosing ChatGPT again brings back its account and buttons as they were, with no new sign-in and no call: " + Look() + ", height " + form.Height + " of " + height);
                });
                service.ShowAIOptions(main);
                await first;
                // A small screen, then large text, worked by keyboard alone.
                foreach (var (name, size, scale) in new[] { ("a small screen", new Size(800, 420), 1f), ("large text", new Size(1000, 700), 1.6f) })
                {
                    var small = InAIOptions(async form =>
                    {
                        var body = Part<Panel>(form, "aiBody"); var combo = Part<ComboBox>(form, "aiProvider");
                        await Wait(() => tutor.Connected && Part<Button>(form, "aiClose").Focused, "the keyboard starts on Close with " + name);
                        Rectangle screen = new(form.Location, size * form.DeviceDpi / 96);
                        form.ReadScreen = () => screen;
                        if (scale != 1) form.Font = new Font(form.Font.FontFamily, form.Font.Size * scale);
                        typeof(frmAIOptions).GetMethod("FitScreen", Members)!.Invoke(form, null);
                        bool Inside(Control part) => form.RectangleToScreen(form.ClientRectangle).Contains(part.Parent.RectangleToScreen(part.Bounds));
                        bool Seen(Control part) => Inside(part) && body.RectangleToScreen(body.ClientRectangle).Contains(part.Parent.RectangleToScreen(part.Bounds));
                        var buttons = new[] { "aiPrimary", "aiSecondary", "aiClose" }.Select(part => Part<Button>(form, part)).Where(part => part.Visible).ToArray();
                        bool kept = form.Height <= screen.Height && body.VerticalScroll.Visible && buttons.Length > 1 && buttons.All(Inside) && Seen(combo)
                            && Part<Label>(form, "aiCopilotExplanation").Font.Size == form.Font.Size;
                        if (!kept) Console.WriteLine($"form {form.Bounds} of {screen}, body {body.Bounds} scrolling {body.VerticalScroll.Visible} at {body.AutoScrollPosition}, picker {Seen(combo)}, buttons {string.Join(" ", buttons.Select(part => part.Name + Inside(part)))}");
                        Check(kept, $"with {name} AI Options opens at the top and keeps its sign-in buttons and Close in view");
                        SaveForm(form, "ai-options-ask-" + name.Replace(' ', '-'));
                        await Wait(() => combo.Enabled, "a provider can be chosen with " + name);
                        combo.SelectedIndex = combo.FindStringExact(CopilotRequest.Title);
                        var shut = Part<Button>(form, "aiClose");
                        bool asked = form.Height <= screen.Height && Inside(shut) && shut.Focused && Seen(combo) && Seen(Part<Control>(form, "aiCopilotExplanation"))
                            && Seen(Part<Control>(form, "aiCopilotGuide")) && Seen(Part<Label>(form, "aiInUse"));
                        if (!asked) Console.WriteLine($"form {form.Bounds} of {screen}, body {body.Bounds} scrolling {body.VerticalScroll.Visible} at {body.AutoScrollPosition}, picker {Seen(combo)}, Close {Inside(shut)} focused {shut.Focused}");
                        Check(asked, $"with {name} the whole request for Microsoft Copilot is in view, with Close");
                        SaveForm(form, "ai-options-ask-chosen-" + name.Replace(' ', '-'));
                        if (scale == 1) { var held = new byte[256]; held[(int)Keys.ControlKey] = 0x80; SetKeyboardState(held); }   // SendKey takes it off
                        foreach (string part in new[] { "aiProvider", "aiCopilotEmail", "aiCopilotCopy", "aiCopilotGuide" })
                        {
                            SendKey(form, Keys.Tab);
                            try { await Wait(() => Part<Control>(form, part).Focused, "Tab reaches " + part + " with " + name); }
                            catch { Console.WriteLine(KeyboardNow(form)); throw; }
                            Check(Seen(Part<Control>(form, part)), $"with {name} the focused control is in view: {part}");
                        }
                        int before = copies.Count;
                        Part<Button>(form, "aiCopilotCopy").Focus();
                        SendKey(form, Keys.Space);
                        await Wait(() => copies.Count == before + 1, "Space copies the request with " + name);
                        SendKey(form, Keys.Escape);
                        await Wait(() => !form.Visible, "Escape closes AI Options with " + name);
                    });
                    service.ShowAIOptions(main);
                    await small;
                }
                Check(drafts.Count == 1, "closing AI Options leaves no draft behind");
                Check(State() == before, "the provider, account, sharing and draft are as they were: " + State().Replace(tutor.Account?.Recipient ?? "?", "the account"));
                var second = InAIOptions(async form =>
                {
                    var block = Part<Control>(form, "aiCopilotRequest"); var combo = Part<ComboBox>(form, "aiProvider");
                    Label account = Part<Label>(form, "aiAccount"), still = Part<Label>(form, "aiInUse");
                    await Wait(() => tutor.Connected && combo.Enabled, "ChatGPT is connected when the window is opened again");
                    Check(!block.Visible && combo.Text == "ChatGPT" && account.Visible, "the window opens on the provider in use, without the request");
                    combo.SelectedIndex = combo.FindStringExact(CopilotRequest.Title);
                    Check(block.Visible && !account.Visible, "the request is offered again when Microsoft Copilot is chosen again");
                    void Refresh() => typeof(frmAIOptions).GetMethod("ShowCopilotSetup", Members)!.Invoke(form, [false]);
                    // The policy changes while the window is open.
                    request.Policy = new("ChatGPT", null, null); Part<Button>(form, "aiCopilotEmail").PerformClick();
                    Check(drafts.Count == 1 && !block.Visible && !still.Visible && tutor.Connected && combo.Text == "ChatGPT" && !combo.Enabled && account.Visible
                        && !combo.Items.Contains(CopilotRequest.Title),
                        "a provider fixed meanwhile withdraws the request before it acts, and the window shows ChatGPT again");
                    request.Policy = new(null, tenant, null);
                    Refresh();
                    var alone = Part<Button>(form, "aiSetupGuide");
                    Check(!block.Visible && alone.Visible, "settings that become incomplete leave the guide alone");
                    alone.PerformClick();
                    Check(guides.Count == 2 && guides[^1] == CopilotRequest.Guide, "the guide opens from the incomplete settings");
                    request.Policy = ready; Refresh();
                    Check(!block.Visible && !alone.Visible && combo.Items.Contains(CopilotRequest.Title) && combo.Text == "ChatGPT" && tutor.IsChatGPT,
                        "once IT has set Copilot up it is offered without reopening the window, and ChatGPT stays chosen");
                    // IT sets Copilot up while the request is on screen.
                    request.Policy = none; form.UpdateConnection();
                    await Wait(() => combo.Enabled, "a provider can be chosen once the request is free again");
                    combo.SelectedIndex = combo.FindStringExact(CopilotRequest.Title);
                    Check(block.Visible && still.Visible && !account.Visible && tutor.IsChatGPT, "the request shows again where Copilot is no longer set up");
                    request.Policy = ready; Refresh();
                    Check(!block.Visible && !still.Visible && account.Visible && combo.Text == "ChatGPT" && combo.Items.Contains(CopilotRequest.Title) && tutor.IsChatGPT,
                        "when IT sets Copilot up while the request is shown, the window returns to the provider in use and Copilot becomes a real choice");
                    request.Policy = none;
                });
                service.ShowAIOptions(main);
                await second;
                var query = drafts[0]["mailto:?".Length..].Split('&').Select(part => part.Split('=')).ToDictionary(part => part[0], part => Uri.UnescapeDataString(part[1]));
                Check(drafts[0].StartsWith("mailto:?", StringComparison.Ordinal) && query.Count == 2 && query["subject"] == "Enable Microsoft Copilot in StatsDirect"
                    && copies[0] == query["subject"] + "\r\n\r\n" + query["body"] && query["body"].StartsWith("Dear IT Support,\r\n\r\n", StringComparison.Ordinal)
                    && query["body"].Contains("“Set up Microsoft Copilot for your organisation”"), "the draft has no recipient and holds the same words as the copy");
                Check(drafts.Concat(copies).Concat(guides).All(sent => !sent.Contains("TRE_PRIVATE") && !sent.Contains(tenant) && !sent.Contains(client)
                    && PersonalWords.All(word => !sent.Contains(word, StringComparison.OrdinalIgnoreCase))), "no document, account or organisation detail leaves in the request");
            }
            finally { CloseTestDocument(grid); }
        }
    }

    private static Control Skip(Control form, Control from)
    {
        while (from is not Button) from = form.GetNextControl(from, true);
        return from;
    }

    /// <summary>A key as the window's own message loop receives it, with no other key held: somebody who types on the computer
    /// meanwhile can leave Ctrl or Shift held in this thread too, and Ctrl+Tab or Shift+Tab goes elsewhere.</summary>
    private static void SendKey(Form form, Keys key)
    {
        SetKeyboardState(new byte[256]);
        IntPtr focus = form.ActiveControl is { } active ? Innermost(active).Handle : form.Handle;
        PostMessage(focus, 0x100, (IntPtr)(int)key, IntPtr.Zero);
        PostMessage(focus, 0x101, (IntPtr)(int)key, IntPtr.Zero);
    }
    /// <summary>Where the keyboard is, for a check that fails now and then.</summary>
    private static string KeyboardNow(Form form)
    {
        IntPtr focus = GetFocus(), window = GetActiveWindow();
        return $"keyboard: the dialog's control is {form.ActiveControl?.Name ?? "none"}; the focus is in {(focus == IntPtr.Zero ? "no window of this thread" : Control.FromChildHandle(focus)?.Name ?? "a window of another kind")}; "
            + $"the active window is {(window == form.Handle ? "the dialog" : Control.FromHandle(window)?.GetType().Name ?? "none")}; keys held: {Control.ModifierKeys}";
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetFocus();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
    private static Control Innermost(Control control) => control is ContainerControl { ActiveControl: { } inner } ? Innermost(inner) : control;

    private static void SaveForm(Form form, string name)
    {
        using var image = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
        image.Save(Path.Combine(artifacts, name + ".png"));
    }
}

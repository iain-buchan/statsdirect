using System.Drawing;
using System.Text.Json.Nodes;
using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    /// <summary>The request for IT in AI Options: when it is offered, what it holds, and that it changes nothing else.</summary>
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
                Check(Part<Control>(form, "aiCopilotRequest").Visible == (expected == CopilotSetup.Request)
                    && Part<Button>(form, "aiSetupGuide").Visible == (expected == CopilotSetup.GuideOnly)
                    && combo.Items.Contains(CopilotRequest.Title) == service.Tutor.OffersCopilot,
                    $"with {state} AI Options offers {(expected == CopilotSetup.Request ? "the request" : expected == CopilotSetup.GuideOnly ? "the guide alone" : "neither the request nor the guide")}");
                SaveForm(form, "ai-options-ask-" + state.Replace(' ', '-').Replace(",", ""));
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
                await Wait(() => service.Tutor.Checked, "AI Options is ready for the guide");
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
                    await Wait(() => tutor.Connected, "ChatGPT stays connected beside the request");
                    var block = Part<Control>(form, "aiCopilotRequest");
                    Button email = Part<Button>(form, "aiCopilotEmail"), copy = Part<Button>(form, "aiCopilotCopy"), guide = Part<Button>(form, "aiCopilotGuide");
                    Label status = Part<Label>(form, "aiCopilotStatus"); var text = Part<TextBox>(form, "aiCopilotText");
                    Check(block.AccessibilityObject.Role == AccessibleRole.Grouping && block.AccessibilityObject.Name == CopilotRequest.Title
                        && (email.Text, copy.Text, guide.Text) == ("&Email IT…", "Copy re&quest", "IT setup &guide")
                        && new[] { email, copy, guide }.All(button => button.TabStop && !string.IsNullOrEmpty(button.AccessibilityObject.Description)),
                        "the request is a named group of three described buttons");
                    Check(block.Top > Part<ComboBox>(form, "aiProvider").Top && block.Bottom <= Part<Label>(form, "aiAccount").Top
                        && Part<Button>(form, "aiPrimary").Visible && Part<Button>(form, "aiClose").Visible,
                        "the request sits directly below the provider picker and leaves the sign-in buttons in place");
                    var reached = new List<Control>();
                    for (Control next = Part<ComboBox>(form, "aiProvider"); reached.Count < 3; reached.Add(next)) next = form.GetNextControl(next, true) is var c && c is Button ? c : Skip(form, c);
                    Check(reached.SequenceEqual([email, copy, guide]), "Tab goes from the provider picker to the three buttons in order");
                    int questions = request.ChatGPT.Questions, signIns = request.ChatGPT.SignIns, launches = request.ChatGPT.Launches, lines = request.ChatGPT.Lines.Length;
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
                            && Part<Label>(form, "aiCopilotTitle").Font.Size == form.Font.Size;
                        if (!kept) Console.WriteLine($"form {form.Bounds} of {screen}, body {body.Bounds} scrolling {body.VerticalScroll.Visible} at {body.AutoScrollPosition}, picker {Seen(combo)}, buttons {string.Join(" ", buttons.Select(part => part.Name + Inside(part)))}");
                        Check(kept, $"with {name} AI Options opens at the top and keeps its sign-in buttons and Close in view");
                        SaveForm(form, "ai-options-ask-" + name.Replace(' ', '-'));
                        foreach (string part in new[] { "aiProvider", "aiCopilotEmail", "aiCopilotCopy", "aiCopilotGuide" })
                        {
                            SendKey(form, Keys.Tab);
                            await Wait(() => Part<Control>(form, part).Focused, "Tab reaches " + part + " with " + name);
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
                    var block = Part<Control>(form, "aiCopilotRequest");
                    await Wait(() => block.Visible, "the request is offered again when the window is opened again");
                    // The policy changes while the window is open.
                    request.Policy = new("ChatGPT", null, null); Part<Button>(form, "aiCopilotEmail").PerformClick();
                    Check(drafts.Count == 1 && !block.Visible && tutor.Connected, "a provider fixed meanwhile withdraws the request before it acts");
                    request.Policy = new(null, tenant, null);
                    typeof(frmAIOptions).GetMethod("ShowCopilotSetup", Members)!.Invoke(form, null);
                    var alone = Part<Button>(form, "aiSetupGuide");
                    Check(!block.Visible && alone.Visible, "settings that become incomplete leave the guide alone");
                    alone.PerformClick();
                    Check(guides.Count == 2 && guides[^1] == CopilotRequest.Guide, "the guide opens from the incomplete settings");
                    request.Policy = ready; typeof(frmAIOptions).GetMethod("ShowCopilotSetup", Members)!.Invoke(form, null);
                    var combo = Part<ComboBox>(form, "aiProvider");
                    Check(!block.Visible && !alone.Visible && combo.Items.Contains(CopilotRequest.Title) && combo.Text == "ChatGPT" && tutor.IsChatGPT,
                        "once IT has set Copilot up it is offered without reopening the window, and ChatGPT stays chosen");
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

    /// <summary>A key as the window's own message loop receives it.</summary>
    private static void SendKey(Form form, Keys key)
    {
        IntPtr focus = form.ActiveControl is { } active ? Innermost(active).Handle : form.Handle;
        PostMessage(focus, 0x100, (IntPtr)(int)key, IntPtr.Zero);
        PostMessage(focus, 0x101, (IntPtr)(int)key, IntPtr.Zero);
    }
    private static Control Innermost(Control control) => control is ContainerControl { ActiveControl: { } inner } ? Innermost(inner) : control;

    private static void SaveForm(Form form, string name)
    {
        using var image = new Bitmap(form.Width, form.Height);
        form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
        image.Save(Path.Combine(artifacts, name + ".png"));
    }
}

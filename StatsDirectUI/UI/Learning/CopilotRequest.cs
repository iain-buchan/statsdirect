using System;
using System.Drawing;
using System.Windows.Forms;
using System.Windows.Forms.Automation;

namespace StatsDirect.UI.Learning;

/// <summary>What AI Options offers about setting up Microsoft Copilot under the effective policy.</summary>
internal enum CopilotSetup { None, Request, GuideOnly }

/// <summary>The request to an IT team. StatsDirect for Mac uses the same words. It is fixed text: nothing about the user, the
/// computer, the policy or any document goes into it.</summary>
internal static class CopilotRequest
{
    internal const string Title = "Microsoft Copilot (work or school)";
    internal const string Explanation = "Your organisation needs to set up Microsoft Copilot for StatsDirect. You can send a request to your IT team or copy it into a support ticket.";
    internal const string Guide = "basics/copilot_setup.htm";
    internal const string Subject = "Enable Microsoft Copilot in StatsDirect";
    internal const string Copied = "Request copied";
    internal const string NoMail = "Couldn’t open your email app. Use Copy request to paste this into a support ticket.";
    internal const string NoClipboard = "Couldn’t copy the request. Select the text below for your support ticket.";
    /// <summary>Said below the request. Looking at it changes nothing: the provider chosen before stays chosen.</summary>
    internal static string StillUses(string provider) => "Your AI provider is still " + provider + ". Choose it above to return to its account and settings.";
    internal const string NoneChosen = "No AI provider is chosen yet. To use AI in StatsDirect now, choose another provider above.";
    internal static readonly string Body = string.Join("\r\n\r\n",
        "Dear IT Support,",
        "Could you please review whether I can use Microsoft Copilot with my work or school account in StatsDirect?",
        "StatsDirect supports a Microsoft Entra application registered by our organisation. IT can make Copilot the only AI provider in StatsDirect. Please review Microsoft Work IQ access, permissions, costs and our information governance requirements before enabling it.",
        "The setup instructions are in StatsDirect Help under “Set up Microsoft Copilot for your organisation”.",
        "Many thanks.");
    internal static readonly string Text = Subject + "\r\n\r\n" + Body;
    /// <summary>A draft with no recipient. The user addresses, checks and sends it in their own email program.</summary>
    internal static readonly string Draft = "mailto:?subject=" + Uri.EscapeDataString(Subject) + "&body=" + Uri.EscapeDataString(Body);
}

/// <summary>The block below the provider picker, shown while the picker shows Microsoft Copilot where the organisation has not
/// set it up. The picker names it, so it has no heading of its own. It contacts no provider and changes no choice, sign-in or
/// permission.</summary>
internal sealed class CopilotRequestPanel : FlowLayoutPanel
{
    private readonly Label status;
    private readonly TextBox text;

    internal CopilotRequestPanel(LearningService service, Func<CopilotSetup> refresh, Action openGuide, int width)
    {
        Name = "aiCopilotRequest"; AccessibleName = CopilotRequest.Title; AccessibleRole = AccessibleRole.Grouping;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; FlowDirection = FlowDirection.TopDown; WrapContents = false;
        Margin = new Padding(0, 4, 0, 10);
        Label Line(string name, string words) => new()
        {
            Name = name, AutoSize = true, UseMnemonic = false, MaximumSize = new Size(width, 0), Margin = new Padding(0, 0, 0, 6), Text = words
        };
        status = Line("aiCopilotStatus", "");
        status.Visible = false; status.LiveSetting = AutomationLiveSetting.Polite;
        text = new TextBox
        {
            Name = "aiCopilotText", AccessibleName = "Request to IT", Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Size = new Size(width, 130), Margin = new Padding(0, 0, 0, 6), Text = CopilotRequest.Text, Visible = false
        };
        // The buttons wrap in a narrow window or with large text.
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MaximumSize = new Size(width, 0), Margin = Padding.Empty };
        buttons.Controls.AddRange([
            Ask("aiCopilotEmail", "&Email IT…", "Opens an email for you to address, check and send. StatsDirect sends nothing.", () =>
            {
                try { service.OpenMailDraft(CopilotRequest.Draft); Say(""); }
                catch (Exception) { Say(CopilotRequest.NoMail); }
            }),
            Ask("aiCopilotCopy", "Copy re&quest", "Copies the request, to paste into a support ticket.", () =>
            {
                bool copied = true;
                try { service.CopyRequest(CopilotRequest.Text); }
                catch (Exception) { copied = false; }
                text.Visible = !copied;
                Say(copied ? CopilotRequest.Copied : CopilotRequest.NoClipboard);
            }),
            GuideButton("aiCopilotGuide", openGuide)]);
        Controls.AddRange([Line("aiCopilotExplanation", CopilotRequest.Explanation), buttons, status, text]);

        // The policy may have changed since the window was drawn.
        Button Ask(string name, string caption, string description, Action act) =>
            Action(name, caption, description, () => { if (refresh() == CopilotSetup.Request) act(); });
    }

    internal static Button GuideButton(string name, Action open) =>
        Action(name, "IT setup &guide", "Opens the instructions for IT in StatsDirect Help.", open);

    private static Button Action(string name, string caption, string description, Action act)
    {
        var button = new Button
        {
            Name = name, Text = caption, AccessibleDescription = description, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(6, 1, 6, 1), Margin = new Padding(0, 0, 8, 6)
        };
        var help = new ToolTip();
        help.SetToolTip(button, description);
        button.Disposed += (_, _) => help.Dispose();
        button.Click += (_, _) => act();
        return button;
    }

    private void Say(string words)
    {
        status.Text = words;
        status.Visible = words.Length != 0;
        // Copying twice is announced twice.
        if (status.IsHandleCreated && status.Visible) status.AccessibilityObject.RaiseLiveRegionChanged();
    }
}

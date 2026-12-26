using System;
using System.Windows.Forms;

namespace StatsDirect.UI.Learning;

/// <summary>
/// Telling StatsDirect about an unsuitable AI answer. The command stands at the end of the pane's More menu and in the right-click
/// menu of a conversation, once there is an answer. It opens a draft in the user's own email program. The draft names the version
/// and the AI provider, holds nothing from the conversation, and goes nowhere unless the user sends it.
/// </summary>
internal static class AnswerReport
{
    internal const string Command = "Report an AI answer…";
    internal const string Address = "info@statsdirect.com";
    internal const string Subject = "AI answer in StatsDirect";
    internal const string NoMail = "Couldn’t open your email app. Please write to " + Address + ".";

    internal static string Body(AIProvider provider, string version) => string.Join("\r\n",
        "I would like to report an AI answer in StatsDirect " + version + " for Windows.",
        "AI provider: " + AIConnectionText.ProviderName(provider),
        "", "What is wrong with the answer:", "", "",
        "The answer (optional; please leave out anything confidential):", "", "");

    internal static string Draft(AIProvider provider) => "mailto:" + Address
        + "?subject=" + Uri.EscapeDataString(Subject)
        + "&body=" + Uri.EscapeDataString(Body(provider, new MajorMinorPoint(Application.ProductVersion).ToString()));
}

using StatsDirect.UI;
using StatsDirect.UI.Learning;

internal static partial class Program
{
    // Exercise a new profile with each machine lock. Use the production policy resolver
    // and AI Options, without reading or changing a real administrator's policy.
    private static async Task TestManagedProviders(frmMain main)
    {
        foreach (var provider in new[] { AIProvider.ChatGPT, AIProvider.MicrosoftCopilot, AIProvider.Claude })
        foreach (int level in new[] { 1, 2, 3 })
        {
            string label = $"{provider} locked, level {level}";
            var fixture = new CopilotFixture($"managed-{provider}-{level}")
            {
                Policy = provider == AIProvider.MicrosoftCopilot
                    ? new("MicrosoftCopilot", CopilotFixture.OrganisationTenant, CopilotFixture.OrganisationClient)
                    : new(provider.ToString(), null, null),
                Level = ChatGPTTutor.ResolveSecurityLevel(level, null, null)
            };
            var claude = new ClaudeFixture($"managed-key-{level}");
            fixture.ClaudeEndpoint = claude.Client;
            using var service = UseService(main, label, fixture.Start(), fixture.Pages);
            var tutor = service.Tutor;
            var options = InAIOptions(async form =>
            {
                await Wait(() => tutor.Checked || tutor.Disabled, label + " settings resolved");
                var picker = Part<ComboBox>(form, "aiProvider");
                var restriction = Part<Label>(form, "aiRestriction");
                var primary = Part<Button>(form, "aiPrimary");
                Check(tutor.Provider == provider && tutor.ProviderLocked && !picker.Enabled
                    && picker.Text.StartsWith(tutor.ProviderName) && restriction.Visible,
                    label + " identifies the locked provider");
                Check(tutor.Disabled == (level == 3) && tutor.DataSharingDisabled == (level != 1)
                    && (level == 3 ? !primary.Visible && !Part<Button>(form, "aiSecondary").Visible
                        : primary.Visible && primary.Enabled), label + " applies sign-in and sharing controls separately");
                Check(level == 3 ? restriction.Text == ChatGPTTutor.PolicyMessage
                    : restriction.Text.Contains(tutor.ProviderName)
                        && restriction.Text.Contains(AIConnectionText.SharingPolicy(provider)) == (level == 2),
                    label + " explains the actual restriction");
                if (level == 2)
                {
                    Check(Part<Label>(form, "aiGuidance").Text.Contains(AIConnectionText.RestrictedSharing),
                        label + " explains what is sent");
                    using var image = new Bitmap(form.Width, form.Height);
                    form.DrawToBitmap(image, new Rectangle(Point.Empty, form.Size));
                    image.Save(Path.Combine(artifacts, $"managed-{provider}-level2.png"));
                }
            });
            service.ShowAIOptions(main);
            await options;
            await Reject(() => service.ChangeProviderAsync(provider == AIProvider.ChatGPT ? AIProvider.Claude : AIProvider.ChatGPT),
                label + " cannot switch provider");
            Check((provider == AIProvider.ChatGPT && level != 3 || fixture.ChatGPT.Launches == 0)
                && (provider == AIProvider.MicrosoftCopilot && level != 3 || fixture.Silent == 0)
                && fixture.Interactive == 0 && fixture.Prompts.Count == 0 && fixture.Pages.Count == 0
                && claude.Checks == 0 && claude.Prompts.Count == 0, label + " starts no unauthorised connection");
        }
    }
}

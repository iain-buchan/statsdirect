using Microsoft.Win32;
using System;
using System.IO;
using System.Security;

namespace StatsDirect.UI.Learning;

internal enum AIProvider { ChatGPT, MicrosoftCopilot, Claude }

/// <summary>Machine policy only. The two public identifiers select a single organisation's Entra desktop app.</summary>
internal sealed record AIProviderPolicy(string Provider, string TenantId, string ClientId)
{
    internal static AIProvider? Parse(string value) => value?.ToUpperInvariant() switch
    {
        "CHATGPT" => AIProvider.ChatGPT,
        "MICROSOFTCOPILOT" => AIProvider.MicrosoftCopilot,
        "CLAUDE" => AIProvider.Claude,
        _ => null
    };
    // Unmanaged preview: a single-tenant app. These public identifiers do not give access to any account.
    private const string PreviewTenant = "4d5f7035-0b78-4fdb-bb2c-8a910b300ffd";
    private const string PreviewClient = "376eaaba-acfd-4e77-96ec-7daed7b236be";
    internal const string Invalid = "AI settings are incomplete or invalid. Ask IT to check AIProvider, CopilotTenantId and CopilotClientId.";
    internal const string Conflict = "The required ChatGPT workspace conflicts with the required AI provider. Ask IT to check the AI policy.";
    internal const string Changed = "Your organisation’s AI settings changed. Restart StatsDirect before connecting.";

    internal static AIProviderPolicy Read()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(ChatGPTTutor.RegistryPolicyPath);
        string ReadString(string name) => key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) switch
        {
            null => null,
            string value when key.GetValueKind(name) == RegistryValueKind.String => value,
            _ => ""
        };
        return new(ReadString("AIProvider"), ReadString("CopilotTenantId"), ReadString("CopilotClientId"));
    }

    internal sealed record Resolved(AIProvider? RequiredProvider, string TenantId, string ClientId, string Error = null, bool IsPreview = false);

    internal static Resolved Resolve(Func<AIProviderPolicy> read, bool restricted, Func<object> workspace)
    {
        try
        {
            var raw = read();
            if (raw == null) return new(null, null, null, Invalid);
            var force = Parse(raw.Provider);
            if (raw.Provider != null && force == null) return new(null, null, null, Invalid);
            if (restricted && workspace() != null)
            {
                if (force is AIProvider.MicrosoftCopilot or AIProvider.Claude) return new(force, null, null, Conflict);
                force = AIProvider.ChatGPT;
            }
            if (raw.TenantId == null && raw.ClientId == null && force != AIProvider.MicrosoftCopilot)
                return new(force, PreviewTenant, PreviewClient, IsPreview: true);
            if (!Guid.TryParseExact(raw.TenantId, "D", out var tenant) || tenant == Guid.Empty
                || !Guid.TryParseExact(raw.ClientId, "D", out var client) || client == Guid.Empty)
                return new(force, null, null, Invalid);
            return new(force, tenant.ToString("D"), client.ToString("D"));
        }
        catch (Exception ex) when (ex is SecurityException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new(null, null, null, Invalid);
        }
    }
}

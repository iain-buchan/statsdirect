using Microsoft.Win32;
using System;
using System.IO;
using System.Security;
using System.Threading;

namespace StatsDirect.UI.Learning;

internal sealed partial class ChatGPTTutor
{
    // One tutor serves all panes for the life of the main window. Switching accounts, starting
    // a conversation or changing providers cannot reset this total. No question or identity is kept.
    private long copilotRequests;
    private const string RequestLimitName = "CopilotRequestsPerLaunch";
    internal Func<object> ReadCopilotRequestLimit { private get; init; } = ConfiguredCopilotRequestLimit;

    private static object ConfiguredCopilotRequestLimit()
    {
        using var machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var key = machine.OpenSubKey(RegistryPolicyPath);
        // GetValue alone can return its default for unsupported registry types as well as absent values.
        if (key == null || Array.FindIndex(key.GetValueNames(),
            name => string.Equals(name, RequestLimitName, StringComparison.OrdinalIgnoreCase)) < 0) return null;
        if (key.GetValueKind(RequestLimitName) != RegistryValueKind.DWord) return -1;
        return key.GetValue(RequestLimitName, -1, RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    // Only an absent setting means unlimited. Re-read at each send so a changed policy takes
    // effect even between opening a conversation and actually dispatching its first question.
    private int? CopilotRequestLimit()
    {
        try
        {
            return ReadCopilotRequestLimit() switch
            {
                null => null,
                int n when n >= 0 => n,
                _ => -1
            };
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or ArgumentException)
        {
            return -1;
        }
    }

    internal string CopilotUsageText
    {
        get
        {
            string usage = $"Copilot requests since launch · {Interlocked.Read(ref copilotRequests):N0}";
            return CopilotRequestLimit() switch
            {
                null => usage,
                < 0 => usage + " (limit unavailable)",
                int limit => $"{usage} of {limit:N0}"
            };
        }
    }

    internal void CheckCopilotLimit()
    {
        if (CopilotRequestLimit() is not int limit) return;
        if (limit < 0) throw new InvalidOperationException(
            $"The Copilot request limit is unavailable. Ask IT to check {RequestLimitName}. No question was sent.");
        if (Interlocked.Read(ref copilotRequests) >= limit) throw new InvalidOperationException(
            "The Copilot request limit for this launch has been reached. No question was sent.");
    }

    // ConverseAsync serializes questions. CopilotClient checks the limit and calls this once
    // on the UI thread, with no await between the final check and HTTP dispatch. Count even if
    // Stop or a service error follows. Creating an empty conversation never calls this method.
    internal void CopilotDispatched() => Interlocked.Increment(ref copilotRequests);
}

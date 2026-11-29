using System;
using System.IO;
using System.Security.Cryptography;

namespace StatsDirect.UI;

/// <summary>
/// The example workbook this version distributes (Data\test.xlsx). A workbook opened from a file with this length and
/// SHA-256 holds the published example data and nothing else, so AI Assist may share it without asking the user to
/// confirm that it holds no person identifiable information. tests/Learning checks both values against the shipped file.
/// </summary>
internal static class DistributedExample
{
    internal const long Length = 95814;
    internal const string Sha256 = "8878B9C9F866D350214206E0158207C1C2068BA987505E96D9C960115466D3C8";

    internal static bool Matches(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length != Length) return false;
            using var stream = file.OpenRead();
            return Convert.ToHexString(SHA256.HashData(stream)) == Sha256;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }
}

using System;
using System.IO;
using System.Security.Cryptography;

namespace StatsDirect.UI;

/// <summary>
/// Identity of the workbook shipped with Help > Example workbook. tests/Learning checks the length and SHA-256.
/// </summary>
internal static class DistributedExample
{
    internal const string FileName = "test.xlsx";
    internal const string DisplayName = "Example workbook";
    internal static string BundledPath => Path.Combine(AppContext.BaseDirectory, "Data", FileName);

    internal const long Length = 95814;
    internal const string Sha256 = "8878B9C9F866D350214206E0158207C1C2068BA987505E96D9C960115466D3C8";

    internal static bool Matches(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Matches(stream);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    internal static bool Matches(Stream stream) =>
        stream.Length == Length && Convert.ToHexString(SHA256.HashData(stream)) == Sha256;
}

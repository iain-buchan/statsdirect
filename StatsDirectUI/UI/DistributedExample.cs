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

    internal const long Length = 127589;
    internal const string Sha256 = "8EBF87269772018A63D90011BCB24802A496B2E527EB160C0E91FFFE758DB792";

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

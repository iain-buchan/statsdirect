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

    internal const long Length = 127363;
    internal const string Sha256 = "503008AFFDDA776A2831C5B7F02F7DBEF8D7CF60B0BF725DD3DA5190D1D75757";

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

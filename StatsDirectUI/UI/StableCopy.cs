using System;
using System.IO;
using System.Security.Cryptography;

namespace StatsDirect.UI;

// A file that another program may hold open for writing (Excel keeps a file it has open locked against other writers, not
// against readers) is read from a private copy, so that a preview and the data read after it are the same bytes. The source is
// read a second time: one that changed while it was copied is refused, never read in part.
internal static class StableCopy
{
    internal static FileStream Open(string path)
    {
        var copy = new FileStream(Path.Combine(Path.GetTempPath(), "StatsDirect-read-" + Guid.NewGuid().ToString("N") + ".tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
        try
        {
            using var copied = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var source = Source(path))
            {
                byte[] buffer = new byte[81920];
                for (int n; (n = source.Read(buffer)) > 0;)
                {
                    copied.AppendData(buffer, 0, n);
                    copy.Write(buffer, 0, n);
                }
            }
            byte[] again;
            using (var source = Source(path))
                again = SHA256.HashData(source);
            if (!again.AsSpan().SequenceEqual(copied.GetHashAndReset()))
                throw new IOException("The file changed while StatsDirect was reading it. Try again once the other program has finished saving it.");
            copy.Position = 0;
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }

    private static FileStream Source(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
}

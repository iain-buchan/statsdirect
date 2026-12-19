using System;
using System.IO;
using System.Threading;

namespace StatsDirect.UI;

// A separate, short-lived handle serialises read/compare/replace even when the
// destination file does not exist or is about to be renamed. Never take over
// an existing file. Windows releases our lock on process termination as well.
internal static class UserRecord
{
    internal static FileStream Lock(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        long deadline = Environment.TickCount64 + 750;
        while (true)
        {
            try
            {
                return new FileStream(path + ".lock", FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 80 or 183 && Environment.TickCount64 < deadline)
            {
                Thread.Sleep(15);
            }
        }
    }
}

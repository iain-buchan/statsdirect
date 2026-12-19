using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;

namespace StatsDirect.UI;

internal static class IpcSender
{
    internal static string Ticket(Guid id) => "StatsDirect.FileOpen." + id.ToString("N");

    public static bool TryToTellAnotherStatsDirectToOpen(string path) => Send(IpcListener.Name, path);

    internal static bool Send(string pipeName, string path, int timeoutMilliseconds = 2000)
    {
        // The running application's current folder may differ from the launcher's.
        // Resolve relative names here. A malformed path stays with the normal local error UI.
        if (string.IsNullOrWhiteSpace(path)) return false;
        try { path = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        { return false; }
        byte[] bytes = Encoding.UTF8.GetBytes(path);
        if (bytes.Length is 0 or > IpcListener.MaxPathBytes) return false;
        // The ticket is consumed exactly once. If a connection breaks or the
        // UI is busy, reclaim it for local opening. A late UI post then cannot
        // open the same file a second time, even if the acknowledgement was lost.
        Guid id = Guid.NewGuid();
        using var ticket = new EventWaitHandle(true, EventResetMode.AutoReset, Ticket(id));
        try
        {
            using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var limit = new CancellationTokenSource(timeoutMilliseconds);
            pipe.Connect(Math.Min(500, timeoutMilliseconds));
            byte[] packet = new byte[20 + bytes.Length];
            id.TryWriteBytes(packet);
            BitConverter.TryWriteBytes(packet.AsSpan(16), bytes.Length);
            bytes.CopyTo(packet, 20);
            pipe.WriteAsync(packet, limit.Token).AsTask().GetAwaiter().GetResult();
            pipe.ReadExactlyAsync(new byte[1], limit.Token).AsTask().GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or OperationCanceledException) { }
        return !ticket.WaitOne(0);
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using StatsDirect.Utilities;

namespace StatsDirect.UI;

// Each client has its own bounded transaction. The UI, rather than the pipe
// thread, must accept the hand-off before the launching process can exit.
internal sealed class IpcListener : IDisposable
{
    internal static string Name
    {
        get
        {
            using var process = Process.GetCurrentProcess();
            return "StatsDirect.FileOpen.v2." + process.SessionId;
        }
    }
    internal const int MaxPathBytes = 0x3000;
    private static IpcListener current;
    private readonly CancellationTokenSource closing = new();

    public static void StartListening() =>
        current ??= Listen(Name, SdApplication.SoleInstance.OpenFileOnUiThread);

    public static void StopListening()
    {
        current?.Dispose();
        current = null;
    }

    internal static IpcListener Listen(string name, Func<string, Func<bool>, Task> dispatch)
    {
        try { return new IpcListener(name, dispatch); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another ordinary instance can already own the pipe.
            return null;
        }
    }

    private IpcListener(string name, Func<string, Func<bool>, Task> dispatch)
    {
        var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        _ = ServeAsync(pipe, dispatch);
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, Func<string, Func<bool>, Task> dispatch)
    {
        using (pipe)
        {
            try
            {
                while (!closing.IsCancellationRequested)
                {
                    await pipe.WaitForConnectionAsync(closing.Token).ConfigureAwait(false);
                    try
                    {
                        using var limit = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                        limit.CancelAfter(TimeSpan.FromSeconds(3));
                        byte[] header = new byte[20];
                        await pipe.ReadExactlyAsync(header, limit.Token).ConfigureAwait(false);
                        int length = BitConverter.ToInt32(header, 16);
                        if (length is <= 0 or > MaxPathBytes) continue;
                        byte[] bytes = new byte[length];
                        await pipe.ReadExactlyAsync(bytes, limit.Token).ConfigureAwait(false);
                        string ticket = IpcSender.Ticket(new Guid(header.AsSpan(0, 16)));
                        var token = limit.Token;
                        bool Claim()
                        {
                            if (token.IsCancellationRequested || !EventWaitHandle.TryOpenExisting(ticket, out var gate)) return false;
                            using (gate) return gate.WaitOne(0);
                        }
                        await dispatch(Encoding.UTF8.GetString(bytes), Claim).WaitAsync(token).ConfigureAwait(false);
                        await pipe.WriteAsync(new byte[] { 1 }, token).ConfigureAwait(false);
                    }
                    catch (Exception ex)
                    {
                        if (ex is not OperationCanceledException) DiagnosticLog.Write("File hand-off failed: " + ex.Message);
                    }
                    finally { pipe.Disconnect(); }
                }
            }
            catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
            catch (Exception ex) { DiagnosticLog.Write("File listener stopped: " + ex.Message); }
        }
    }

    public void Dispose() => closing.Cancel();
}

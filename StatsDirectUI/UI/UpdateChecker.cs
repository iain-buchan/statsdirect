using StatsDirect.Utilities;
using System;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    delegate void StatusChangedEventHandler(object sender, UpdateCheckerEventArgs e);

    /// <summary>One update check. Start on the UI thread, resolve and fetch off it.
    /// The controls may not have handles yet and may be gone before the answer.</summary>
    abstract class UpdateChecker : IDisposable
    {
        private readonly CancellationTokenSource stop = new();
        private SynchronizationContext ui;
        private StatusChangedEventHandler statusChanged;
        protected CancellationToken Stopped => stop.Token;

        protected void StartCheck(Uri uri, StatusChangedEventHandler handler)
        {
            ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
            statusChanged = handler;
            _ = Task.Run(() => CheckAsync(uri));
        }

        protected virtual Task ResolveAsync(string host, CancellationToken token) => Dns.GetHostAddressesAsync(host, token);

        private async Task CheckAsync(Uri uri)
        {
            try
            {
                await ResolveAsync(uri.DnsSafeHost, Stopped);
                if (Stopped.IsCancellationRequested) return;
                UpdateStatus(false, false, false, "Contacting " + uri.DnsSafeHost + "...");
                using var client = new HttpClient();
                string page = null;
                Exception error = null;
                try { page = Fetch(client, uri); }
                catch (Exception ex) { error = ex; }
                if (!Stopped.IsCancellationRequested) PageDownloaded(page, error, false);
            }
            catch (OperationCanceledException) when (Stopped.IsCancellationRequested) { }
            catch (SocketException)
            {
                UpdateStatus(true, false, false, "Could not resolve " + uri.DnsSafeHost + "; are you connected to a network?");
            }
            catch (Exception ex)
            {
                UpdateStatus(true, false, false, "Could not check for updates: " + ex.Message);
            }
        }

        protected virtual string Fetch(HttpClient client, Uri uri) => client.GetStringAsync(uri, Stopped).GetAwaiter().GetResult();

        protected void UpdateStatus(bool isFinal, bool successful, bool newerVersionAvailable, string message)
        {
            if (Stopped.IsCancellationRequested || statusChanged == null) return;
            try
            {
                ui.Post(_ =>
                {
                    if (Stopped.IsCancellationRequested) return;
                    try
                    {
                        statusChanged?.Invoke(this, new UpdateCheckerEventArgs
                        {
                            IsFinal = isFinal, Succeeded = successful,
                            NewerVersionAvailable = newerVersionAvailable, Message = message
                        });
                    }
                    catch (Exception ex) { DiagnosticLog.Write("Update status callback failed: " + ex); }
                }, null);
            }
            catch (InvalidOperationException) { } // UI thread already exited
        }

        protected abstract void PageDownloaded(string page, Exception error, bool cancelled);

        public void StopCheck()
        {
            statusChanged = null;
            stop.Cancel();
        }

        public void Dispose() => StopCheck();
    }
}

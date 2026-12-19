using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StatsDirect.UI;

/// <summary>Keep a synchronous document operation modal while its child process runs off the UI thread.
/// The delegate owns cancellation and must stop and reap its child before it completes.</summary>
internal static class ExternalWait
{
    internal static T Run<T>(Func<CancellationToken, Task<T>> action, string caption, TimeSpan timeout)
    {
        using var cancel = new CancellationTokenSource();
        using var deadline = new CancellationTokenSource(timeout);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token, deadline.Token);
        Task<T> Start() => Task.Run(() => action(stop.Token), stop.Token);
        Task<T> work = null;
        if (Application.MessageLoop)
        {
            using var dialog = new Form
            {
                Text = caption, ShowInTaskbar = false, ShowIcon = false, StartPosition = FormStartPosition.CenterParent,
                FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
                AutoScaleMode = AutoScaleMode.Font, ClientSize = new Size(350, 90)
            };
            var progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Bounds = new Rectangle(12, 12, 326, 20) };
            var button = new Button { Text = "Cancel", Bounds = new Rectangle(233, 46, 105, 30) };
            dialog.Controls.AddRange([progress, button]);
            void Stop()
            {
                if (!button.Enabled || work?.IsCompleted == true) return;
                button.Enabled = false;
                button.Text = "Stopping…";
                cancel.Cancel();
            }
            button.Click += (_, _) => Stop();
            dialog.CancelButton = button;
            button.DialogResult = DialogResult.None;
            dialog.FormClosing += (_, e) =>
            {
                if (work?.IsCompleted == true) return;
                e.Cancel = true;
                Stop();
            };
            dialog.Shown += async (_, _) =>
            {
                if (dialog.IsDisposed) return;
                work = Start();
                try { await work; }
                catch (Exception) { /* Re-throw on the original document call below. */ }
                if (!dialog.IsDisposed) dialog.DialogResult = DialogResult.OK;
            };
            try { dialog.ShowDialog(Form.ActiveForm); }
            finally
            {
                if (work is { IsCompleted: false }) cancel.Cancel();
            }
            if (work == null) throw new OperationCanceledException();
        }
        else work = Start();
        try { return work.GetAwaiter().GetResult(); }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested && !cancel.IsCancellationRequested)
        {
            throw new TimeoutException(caption + " took too long.", ex);
        }
    }
}

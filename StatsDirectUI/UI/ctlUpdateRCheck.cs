using System;
using System.Diagnostics;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    public partial class ctlUpdateRCheck : UserControl
    {
        private RUpdateChecker checker;
        public event EventHandler NewerVersionAvailable;

        public ctlUpdateRCheck()
        {
            InitializeComponent();
            Disposed += (_, _) => StopCheck();
        }

        public void StopCheck()
        {
            if (null != checker)
                checker.StopCheck();
        }

        public void StartCheck()
        {
            StopCheck();
            UseWaitCursor = true;
            checker = new RUpdateChecker();
            checker.StartCheck(UpdateStatus);
        }

        private void UpdateStatus(object sender, UpdateCheckerEventArgs e)
        {
            if (IsDisposed || Disposing || sender != checker) return;
            FixupUi(e);
            if (e.IsFinal && e.NewerVersionAvailable)
                NewerVersionAvailable?.Invoke(this, EventArgs.Empty);
        }

        private void FixupUi(UpdateCheckerEventArgs e)
        {
            lblStatus.Text = e.Message;
            cmdDownloadR.Visible = e.IsFinal && e.NewerVersionAvailable;
            if (e.IsFinal)
                UseWaitCursor = false;
        }

        private void cmdDownloadR_Click(object sender, EventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("https://cran.r-project.org/bin/windows/base/release.htm") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't launch Web browser to fetch R update", ex, false);
            }
            ((Form)TopLevelControl).Close(); // See #1031; no point leaving the form here.
        }
    }
}

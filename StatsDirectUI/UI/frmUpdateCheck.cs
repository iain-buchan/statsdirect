using System;
using System.Windows.Forms;
using StatsDirect.UI.ToolWindows;

namespace StatsDirect.UI
{
    public partial class frmUpdateCheck : Form, IKeepsToolsInPlace
    {
        private bool IsBackgroundChecker { get; set; }

        /// <summary>The update the check found, for the download; null unless the check ended with a newer version.</summary>
        internal UpdateOffer Offer => ctlUpdateStatsDirectCheck1.Offer;

        public frmUpdateCheck(bool isBackgroundChecker)
        {
            InitializeComponent();

            if (isBackgroundChecker)
            {
                ctlUpdateStatsDirectCheck1.NewerVersionAvailable += ctlUpdateStatsDirectCheck1_NewerVersionAvailable;
                ctlUpdateRCheck1.Visible = false;
            }
            ctlUpdateRCheck1.StartCheck();
            ctlUpdateStatsDirectCheck1.StartCheck();
        }

        void ctlUpdateStatsDirectCheck1_NewerVersionAvailable(object sender, EventArgs e)
        {
            // Already on the UI thread, possibly before the main window was shown.
            if (IsDisposed || Disposing) return;
            StartPosition = FormStartPosition.CenterScreen;
            SdApplication.SoleInstance.ShowWhenMainWindowShown(this, SdApplication.SoleInstance.UpdateCheckClosed);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            ctlUpdateStatsDirectCheck1.StopCheck();
            ctlUpdateRCheck1.StopCheck();
            base.OnFormClosed(e);
        }

        private void cmdClose_Click(object sender, EventArgs e)
        {
            Close();
        }
    }
}

using System;
using System.Drawing;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    public partial class frmLoading : Form
    {
        public frmLoading()
        {
            InitializeComponent();

            //  The designer's 177 x 90 pixels are the logo's own size, and the form does not scale.  On a scaled display that left the logo small and, worse,
            //  distorted: Windows will not make a window narrower than a minimum that grows with the scaling (204 pixels at 150%, 324 at 250%), so the form
            //  came out wider than the logo's shape and the logo was stretched to fit.  Size the form from the logo and the display's scaling, and never
            //  stretch the logo out of proportion whatever size the form ends up.
            Image logo = BackgroundImage;
            if (null != logo)
            {
                double scale = DeviceDpi / 96.0;
                ClientSize = new Size((int)Math.Round(logo.Width * scale), (int)Math.Round(logo.Height * scale));
            }
            BackgroundImageLayout = ImageLayout.Zoom;
        }

        /// <summary>
        /// Keeps the logo on the screen until the main window is finished, with its menus and first document painted, and only then shows
        /// the window. It used to be drawn while it was put together: the first worksheet's boxes and scroll bars flashed in its top left
        /// corner, where they are made, and were drawn again at each step on the way to their places.
        /// </summary>
        internal void CloseWhenShown(Form mainWindow)
        {
            var curtain = WindowCurtain.Hold(mainWindow);
            void MainWindowShown(object sender, EventArgs e)
            {
                mainWindow.Shown -= MainWindowShown;
                // After what the start has still to open, such as the calculator for a shortcut that asks for it
                mainWindow.BeginInvoke(new Action(ShowFinishedWindow));
            }
            void ShowFinishedWindow()
            {
                try
                {
                    // The toolbar's buttons take the state that fits the document when the program is next idle: for the first picture, now.
                    Application.RaiseIdle(EventArgs.Empty);
                }
                finally
                {
                    curtain.Dispose();
                    mainWindow.Update();   // where a message has shown the window before now
                    Close();
                }
            }
            mainWindow.Shown += MainWindowShown;
        }
    }
}

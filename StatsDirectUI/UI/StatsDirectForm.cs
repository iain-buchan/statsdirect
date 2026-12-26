using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Forms;

namespace StatsDirect.UI
{
    /// <summary>
    /// A theoretically abstract superclass of the concrete forms that may be displayed in StatsDirect.
    /// In reality, as the form designer can't cope with abstract superclasses, this is concrete with a whole load of "subclass should have implemented" exceptions.
    /// </summary>
    public /* abstract */ class StatsDirectForm: Form, IForm
    {
        /// <summary>
        /// The path from which the form was loaded, or null if unknown.
        /// </summary>
        protected string path;
        /// <summary>
        /// True if there have been changes made, but the user has said that they're safe to discard
        /// </summary>
        protected bool dirtyButSafeToClose;

        /// <summary>
        /// An internal identity for this form that is unique and persistent for the lifetime of the application.
        /// </summary>
        private readonly string id;

        private static int NEXT_ID = 1;

        /// <summary>This document is coming to the front of the main window: Windows Forms then selects its first control, as the Tab key would.</summary>
        public bool ComingToFront { get; private set; }
        protected override void WndProc(ref Message m)
        {
            const int WM_MDIACTIVATE = 0x222;
            bool before = ComingToFront;
            ComingToFront |= m.Msg == WM_MDIACTIVATE;
            try { base.WndProc(ref m); }
            finally { ComingToFront = before; }
        }

        protected StatsDirectForm()
        {
            id = "StatsDirectForm:" + NEXT_ID++.ToString(CultureInfo.InvariantCulture);
            // Add this in the StatsDirectForm constructor so that it's earlier in the call chain than the subclass' close, and can therefore set variables before the subclass does anything.
            FormClosing += StatsDirectForm_FormClosing;
        }

        void StatsDirectForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            DoOrSwallow(() => SdApplication.SoleInstance.NoteASubformCloseIsStarting());
        }

        private static void DoOrSwallow(Action func)
        {
#if !WATCH_EXCEPTIONS
            try
            {
#endif
            func();
#if !WATCH_EXCEPTIONS
            }
            catch (Exception ex)
            {
                SdApplication.WriteToBlackbox("Unexpected exception in spreadsheet form", ex);
            }
#endif
        }

        /// <summary>
        /// Request the form to save its contents, over existing storage if it has that or to new storage if not.
        /// </summary>
        /// <returns>true if the content was saved, false if not</returns>
        internal /* abstract */ virtual bool SaveContents() { throw new NotSupportedException(); }

        /// <summary>
        /// Request the form to save its contents to new storage.
        /// </summary>
        /// <returns>true if the content was saved, false if not</returns>
        internal /* abstract */ virtual bool SaveAsContents() { throw new NotSupportedException(); }

        /// <summary>
        /// If true, changes have been made to the form since it was last saved.
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool Dirty { get; protected set; }

        internal bool SafeToClose => dirtyButSafeToClose || !Dirty;

        // Only documents created by a failed notebook import use this rollback.
        internal virtual void DiscardNotebookImport()
        {
            Dirty = false;
            dirtyButSafeToClose = true;
            Close();
        }

        /// <summary>
        /// Return true if the form is allowed to close, false if it is not
        /// </summary>
        /// <returns></returns>
        protected bool AllowClose()
        {
            if (!Dirty || dirtyButSafeToClose)   // already answered "No" in this close of the program: not asked again on its retry
                return true;

            DialogResult result = AskToSaveChanges();
            if (DialogResult.Cancel == result)
            {
                SdApplication.SoleInstance.NoteASubformCloseIsCancelled();
                return false;
            }
            if (DialogResult.No == result)
            {
                dirtyButSafeToClose = true;
                return true;
            }
            return SaveContents();
        }

        /// <summary>
        /// The one question a window with changes not saved asks when it closes, the same for a workbook, a report and a script, in the
        /// program's message banner: Yes saves, No closes without saving, Cancel (the default) keeps the window open.
        /// </summary>
        protected DialogResult AskToSaveChanges() =>
            SdApplication.SoleInstance.MsgboxX(Text + " has changes that have not been saved. Do you want to save these changes?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Exclamation, "StatsDirect", false, MessageBoxDefaultButton.Button3);

        /// <summary>
        /// Note that, despite being asked to close, the application is not closing.
        /// Amend any state that may have been touched during the close operation.
        /// </summary>
        internal void NoteNonClosure()
        {
            dirtyButSafeToClose = false;
        }

        /// <summary>
        /// The full path to the file shown in this form, if any
        /// </summary>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal string Path
        {
            get => path;
            set
            {
                path = value;
                // Alert our info, as we may need to update our tab and title
                if (null != Tag)
                    ((WindowInformation)Tag).Path = path;
            }
        }

        /// <param name="isTempFile"></param>
        /// <param name="nameToDisplay">If null or isTempFile is false (the normal case), use the filename.  If non-null and isTempFile is true, use this as the name to be shown for the file.</param>
        /// <param name="filename"></param>
        public /* abstract */ virtual bool OpenFile(string filename, bool isTempFile, string nameToDisplay) { throw new NotImplementedException("Subclass should have implemented"); }

        internal virtual void ShowHelp()
        {
            // By default, show the ambient help.  Subclasses may override this.
            SdApplication.SoleInstance.ShowCurrentHelp();
        }

        public /* abstract */ virtual IList<Pane> AvailablePanes => throw new NotSupportedException();

        public /* abstract */ virtual Pane SelectedPane => throw new NotSupportedException();

        /// <summary>
        /// Helper function for subclasses who want to implement IForm.EnsureActive - they can simply call this.
        /// </summary>
        public void EnsureActive()
        {
            if (this != SdApplication.SoleInstance.ActiveMdiChild)
                Activate();
        }

        /// <summary>
        /// Brings this document to the front of the main window as a click on its tab does.  The Activate of Windows Forms shows it at its smaller
        /// size first, with a title bar of its own, which flashed at the top left before the document filled the window.
        /// </summary>
        public new void Activate()
        {
            if (MdiParent is frmMain main && main.ActiveMdiChild != this)
            {
                main.ActivateMdiChild(this);
                if (main.ActiveMdiChild == this)
                    return;
            }
            base.Activate();
        }

        public string Id()
        {
            return id;
        }

        public virtual bool SelectPane(Pane pane)
        {
            throw new NotImplementedException();
        }

        internal /* abstract */ virtual void EditCopy() { throw new NotSupportedException(); }

        internal /* abstract */ virtual void EditCut() { throw new NotSupportedException(); }

        internal /* abstract */ virtual void EditPaste() { throw new NotSupportedException(); }

        internal virtual bool CanUndo => false;
        internal virtual bool CanRedo => false;
        internal virtual void EditUndo() { }
        internal virtual void EditRedo() { }

        internal /* abstract */ virtual void Print() { throw new NotSupportedException(); }

        /// <summary>Find on the toolbar: the worksheet's Find and Replace, the report's and the script's find bar; nothing for a window with nothing to search.</summary>
        internal virtual void EditFind() { }

        internal WindowInformation WindowInformation => (WindowInformation)Tag;

        /// <summary>
        /// Ensure anything related to batch mode is removed from this window.  Subclasses may override as necessary but should ensure they call base.ClearBatchMode(); the default is to do nothing.
        /// </summary>
        internal virtual void ClearBatchMode()
        {
            // Do nothing
        }
    }
}

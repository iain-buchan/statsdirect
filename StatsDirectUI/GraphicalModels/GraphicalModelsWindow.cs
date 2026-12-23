using System;
using System.Windows.Forms;

namespace StatsDirect.UI;

/// <summary>
/// The Graphical models tab: the diagram editor as a document window of the main window, beside the workbooks, reports and scripts
/// and with the full width of the workspace. There is one, and the editor ends with it: no editor is kept behind a closed tab.
/// </summary>
internal sealed class frmGraphicalModels : StatsDirectForm
{
    private bool ending;

    internal GraphicalModelsView View { get; }

    internal frmGraphicalModels(frmMain owner, frmSpreadsheetGear follow)
    {
        Name = nameof(frmGraphicalModels);
        Text = GraphicalModelsView.Caption;
        Width = 1000; Height = 750;
        View = new GraphicalModelsView(owner, this, follow);
        Controls.Add(View);
        ActiveControl = View;
        CreateFileMenu();
        Activated += (_, _) =>
        {
            if (Tag is WindowInformation info) SdApplication.SoleInstance.NoteFormActivated(info);
            View.CameToFront();
        };
        FormClosing += ClosingTab;
    }

    private void CreateFileMenu()
    {
        // The same automatic MDI menu merging as a worksheet and a report: the tab owns Save, Save As, Close and Print in the File
        // menu while it is in front.
        var menu = new MenuStrip { Name = "graphicalModelsFileMenu", Visible = false };
        var file = new ToolStripMenuItem("&File") { MergeAction = MergeAction.MatchOnly };
        menu.Items.Add(file);
        // The merged menu finishes closing before a dialog opens or the tab closes.
        ToolStripMenuItem Command(string name, string text, Action action, Keys shortcut = Keys.None) =>
            new(text, null, (_, _) => BeginInvoke(new Action(() => { if (!IsDisposed && !Disposing) action(); })))
            {
                Name = name, MergeAction = MergeAction.Replace, ShortcutKeys = shortcut
            };
        file.DropDownItems.Add(Command("graphicalModelsSave", "&Save", () => SaveContents(), Keys.Control | Keys.S));
        file.DropDownItems.Add(Command("graphicalModelsSaveAs", "S&ave As...", () => SaveAsContents(), Keys.Control | Keys.Shift | Keys.S));
        file.DropDownItems.Add(Command("graphicalModelsClose", "&Close", Close));
        file.DropDownItems.Add(Command("graphicalModelsPrint", "&Print...", Print, Keys.Control | Keys.P));
        Controls.Add(menu);
        MainMenuStrip = menu;
    }

    /// <summary>Closes the tab without a question: the editor has ended, or its page could not run.</summary>
    internal void EndTab()
    {
        if (IsDisposed || Disposing) return;
        ending = true;
        Close();
    }

    private void ClosingTab(object sender, FormClosingEventArgs e)
    {
        // When StatsDirect itself closes, the main window asks about the diagram once every document is ready to close
        // (frmMain.DiagramEditsMayGo). A tab closed by itself asks here.
        bool quitting = e.CloseReason == CloseReason.MdiFormClosing;
        if (e.Cancel || (!ending && !quitting && !View.MayClose(false)))
        {
            e.Cancel = true;
            SdApplication.SoleInstance.NoteASubformCloseIsCancelled();
            return;
        }
        SdApplication.SoleInstance.NoteFormClosing(this, e);
        // A tab closed by itself goes at once. When the main window closes, a later window can still refuse, so this one stays in
        // place until the close is certain.
        if (!quitting)
        {
            Visible = false;
            MdiParent = null;
        }
    }

    // Save puts the diagram in the workbook where a workbook can take it, and otherwise saves a diagram file; Save As saves a
    // diagram file. The page does the work and says what happened, as for its own buttons and keys.
    internal override bool SaveContents() { View.Command("save"); return false; }
    internal override bool SaveAsContents() { View.Command("saveAs"); return false; }
    internal override void EditUndo() => View.Command("undo");
    internal override void EditRedo() => View.Command("redo");
    // The page's own fields take Ctrl+C, Ctrl+X and Ctrl+V. The main toolbar, whose buttons call these, shows for a worksheet only.
    internal override void EditCopy() { }
    internal override void EditCut() { }
    internal override void EditPaste() { }
    internal override void Print() => View.Print();
    internal override void ShowHelp() => View.ShowHelpPage();
}

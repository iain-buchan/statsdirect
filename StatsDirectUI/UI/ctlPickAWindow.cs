using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Windows.Forms;
using StatsDirect.Templates;

namespace StatsDirect.UI
{
    public partial class ctlPickAWindow : UserControl, IFillParameterBag
    {
        private OutputType outputType;
        private readonly string parameterName;
        private RelativePosition writePosition;

        /// <summary>
        /// For use when this control is embedded in a designer-generated form.
        /// </summary>
        public ctlPickAWindow()
        {
            InitializeComponent();
            WritePosition = RelativePosition.AfterSelection;
        }

        public ctlPickAWindow(OutputType outputType, SpecialParameter parameter)
        {
            InitializeComponent();
            parameterName = parameter.Name;
            this.outputType = outputType;
            WritePosition = RelativePosition.AfterSelection;
            if (null != parameter.ExtraData)
                WritePosition = (RelativePosition) ((object[])parameter.ExtraData)[0];
        }

        /// <summary>The sheet the operation read its data from, offered first as the destination; null for none.</summary>
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal Pane SourcePane { get; set; }

        [Browsable(true)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public RelativePosition WritePosition
        {
            get => writePosition;
            set
            {
                switch (value)
                {
                    case RelativePosition.FirstColumn:
                        rdoFirstColumn.Checked = true;
                        break;
                    case RelativePosition.BeforeSelection:
                        rdoBeforeSelection.Checked = true;
                        break;
                    case RelativePosition.ReplaceSelection:
                        rdoReplaceSelection.Checked = true;
                        break;
                    case RelativePosition.AfterSelection:
                        rdoAfterSelection.Checked = true;
                        break;
                    case RelativePosition.LastColumn:
                        rdoLastColumn.Checked = true;
                        break;
                }
                writePosition = value;
            }
        }

        private void SetPanesAndLocations()
        {
            // We don't have the sole instance in design mode, so fake it
            if (DesignMode)
            {
                cboWindows.Items.Add("... destinations go here...");
                return;
            }

            IList<PaneAndPosition> panesAndPositions;
            string newName;
            Pane defaultSelection = null;
            switch (outputType)
            {
                case OutputType.Frame:
                    panesAndPositions = SdApplication.SoleInstance.AvailableFramePanesAndPositions();
                    newName = "New workbook";
                    // The sheet the data came from is offered first, by identity, so that bringing another sheet forward while the prompts
                    // were open does not move the results there; another destination can still be picked.
                    Pane source = SourcePane ?? SdApplication.SoleInstance.SourcePane;
                    bool listed = false;
                    if (null != source)
                        foreach (PaneAndPosition each in panesAndPositions)
                            listed |= source.Equals(each.Pane);
                    if (listed)
                        defaultSelection = source;
                    else if (null != SdApplication.SoleInstance.ActiveGrid && SdApplication.SoleInstance.ActiveGrid.HasWindow)
                        defaultSelection = SdApplication.SoleInstance.ActiveGrid.Window.SelectedPane;
                    break;
                case OutputType.Report:
                    panesAndPositions = SdApplication.SoleInstance.AvailableReportPanesAndPositions();
                    newName = "New report";
                    if (null != SdApplication.SoleInstance.MostRecentlySelectedReport)
                        defaultSelection = SdApplication.SoleInstance.MostRecentlySelectedReport.Pane;
                    rdoFirstColumn.Visible = false;
                    rdoBeforeSelection.Visible = false;
                    rdoReplaceSelection.Visible = false;
                    rdoAfterSelection.Visible = false;
                    rdoLastColumn.Visible = false;
                    break;
                default:
                    throw new ArgumentOutOfRangeException("outputType", outputType, "Only Frame and Report known");
            }
            SetWindows(panesAndPositions, newName, defaultSelection);
        }

        [Browsable(true)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public bool ShowLabel
        {
            get => lblSelectWindow.Visible;
            set => lblSelectWindow.Visible = value;
        }

        [Browsable(true)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Visible)]
        public OutputType OutputType
        {
            get => outputType;
            set => outputType = value;
        }

        internal void SetWindows(IList<PaneAndPosition> info, string newName, Pane defaultSelection)
        {
            int indexToSelect = -1;
            foreach (PaneAndPosition paneAndLocation in info)
            {
                cboWindows.Items.Add(paneAndLocation.Pane);
                if (paneAndLocation.Pane.Equals(defaultSelection))
                    indexToSelect = cboWindows.Items.Count - 1;
            }
            if (null != newName)
                cboWindows.Items.Add(new Pane(newName, null, null));
            cboWindows.WidenListToItems();
            if (indexToSelect >= 0)
                cboWindows.SelectedIndex = indexToSelect;

            if (cboWindows.Items.Count > 0 && cboWindows.SelectedIndex < 0)
                cboWindows.SelectedIndex = 0;
        }

        internal PaneAndPosition SelectedPaneAndPosition()
        {
            if (null == cboWindows.SelectedItem)
                return null;
            return new PaneAndPosition((Pane)cboWindows.SelectedItem, writePosition);
        }

        public event KeyPressEventHandler InsideKeyPress
        {
            add => cboWindows.KeyPress += value;
            remove => cboWindows.KeyPress -= value;
        }

        protected override void Select(bool directed, bool forward)
        {
            cboWindows.Select();
        }

        public Control Fill(ParameterBag outputParameters, bool doValidation)
        {
            PaneAndPosition selectedPaneAndPosition = SelectedPaneAndPosition();
            outputParameters[parameterName] = FilledParameterFactory.Output(selectedPaneAndPosition);
            switch (outputType)
            {
                case OutputType.Frame:
                    // No longer required, as grids are selected more dynamically - and if you output to a different one, we don't want to break where the input's coming from.
                    // SDApplication.SoleInstance.MostRecentlySelectedGrid = selectedPane;
                    break;
                case OutputType.Report:
                    SdApplication.SoleInstance.MostRecentlySelectedReport = selectedPaneAndPosition;
                    break;
                default:
                    throw new ArgumentOutOfRangeException("outputType", outputType, "Only Frame and Report known");
            }
            return null;
        }

        private void ctlPickAWindow_Load(object sender, EventArgs e)
        {
            SetPanesAndLocations();
        }

        private void rdoFirstColumn_CheckedChanged(object sender, EventArgs e)
        {
            if (rdoFirstColumn.Checked)
                writePosition = RelativePosition.FirstColumn;
        }

        private void rdoBeforeSelection_CheckedChanged(object sender, EventArgs e)
        {
            if (rdoBeforeSelection.Checked)
                writePosition = RelativePosition.BeforeSelection;
        }

        private void rdoReplaceSelection_CheckedChanged(object sender, EventArgs e)
        {
            if (rdoReplaceSelection.Checked)
                writePosition = RelativePosition.ReplaceSelection;
        }

        private void rdoAfterSelection_CheckedChanged(object sender, EventArgs e)
        {
            if (rdoAfterSelection.Checked)
                writePosition = RelativePosition.AfterSelection;
        }

        private void rdoLastColumn_CheckedChanged(object sender, EventArgs e)
        {
            if (rdoLastColumn.Checked)
                writePosition = RelativePosition.LastColumn;
        }
    }
}
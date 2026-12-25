using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Data;
using System.Windows.Forms;
using SpreadsheetGear;
using SpreadsheetGear.Commands;
using StatsDirect.Utilities;
using SpreadsheetGear.Windows.Forms;

namespace StatsDirect.UI
{
    public partial class ctlSort : UserControl, IOkable
    {
        private readonly IRange range;
        private readonly WorkbookView workbookView;

        public ctlSort(IRange range, WorkbookView workbookView)
        {
            this.range = range;
            this.workbookView = workbookView;
            InitializeComponent();
            SetControlFromParameter();
            if (range.WorkbookSet.WithLock(() => HeadingHidden(range))) chkUseHeaders.Enabled = false;
            string beside = range.WorkbookSet.WithLock(() => HiddenBeside(range));
            if (beside == null) return;
            // Between the heading choice and the keys. The panel grows by it, so that the keys keep their room. A docked label breaks
            // its lines only at a greatest width.
            var note = new Label { Name = "lblHidden", Text = beside, AutoSize = true, Dock = DockStyle.Top, Padding = new Padding(3, 3, 3, 6) };
            void Fit() => note.MaximumSize = new System.Drawing.Size(ClientSize.Width, 0);
            Fit();
            Controls.Add(note);
            Controls.SetChildIndex(note, 1);
            Height += note.PreferredHeight;
            SizeChanged += (_, _) => Fit();
        }

        /// <summary>
        /// Why these cells cannot be sorted as they are selected, or null. Sort moves the rows of one block, as in Excel: of columns that
        /// were selected apart it sorted only the first, without a word. And unless a filter is at work it moves the values of a hidden
        /// row too, while the row stays hidden where it is: a value that was left out would come back into view, and into the analyses,
        /// and another would go. Excel does not move hidden rows.
        /// </summary>
        internal static string Refusal(IRange selection)
        {
            IRange block = SelectedAreas.Block(selection);
            if (block == null)
                return "Sort works on one block of cells, and you selected separate areas: " +
                    SelectedAreas.Address(selection).Replace("$", string.Empty, StringComparison.Ordinal).Replace(",", ", ", StringComparison.Ordinal) +
                    ". Nothing was sorted. Select one block, then choose Sort again.";
            IWorksheet sheet = block.Worksheet;
            if (HiddenCells.FilterAtWork(sheet)) return null;
            var hidden = HiddenCells.Rows(sheet, block.Row + (HeadingHidden(block) ? 1 : 0), LastRowWithData(block));
            if (hidden.Count == 0) return null;
            bool one = HiddenCells.Count(hidden) == 1;
            return HiddenCells.Subject(hidden, Array.Empty<int>()) + " hidden in the cells that you selected. Sort would bring " + (one ? "its" : "their") +
                " values into view and hide those of " + (one ? "another row" : "other rows") + ". Nothing was sorted. Choose Format, Row, Unhide, then choose Sort again. " +
                "Rows that a filter leaves out (Data, Filter Worksheet Rows) can stay hidden: Sort does not move them.";
        }

        // A hidden first row of words alone holds the names of the columns, which stay where they are: the panel keeps that choice on.
        private static bool HeadingHidden(IRange block)
        {
            if (block.RowCount < 2 || !block.Worksheet.Cells[block.Row, 0].EntireRow.Hidden) return false;
            var cells = (SpreadsheetGear.Advanced.Cells.IValues)block.Worksheet;
            IRange used = block.Worksheet.UsedRange;
            int columns = Math.Min(block.Column + block.ColumnCount, used.Column + used.ColumnCount) - block.Column;
            var names = Enumerable.Range(block.Column, Math.Max(columns, 0)).Select(column => cells[block.Row, column]).Where(value => value != null).ToArray();
            return names.Length > 0 && names.All(value => value.Type == SpreadsheetGear.Advanced.Cells.ValueType.Text);
        }

        // Blank rows below the data stay below it, so a hidden row there is not touched.
        private static int LastRowWithData(IRange block)
        {
            var cells = (SpreadsheetGear.Advanced.Cells.IValues)block.Worksheet;
            IRange used = block.Worksheet.UsedRange;
            int row = Math.Min(block.Row + block.RowCount, used.Row + used.RowCount) - 1;
            int right = Math.Min(block.Column + block.ColumnCount, used.Column + used.ColumnCount) - 1;
            bool Blank()
            {
                for (int column = block.Column; column <= right; column++) if (cells[row, column] != null) return false;
                return true;
            }
            while (row >= block.Row && Blank()) row--;
            return row;
        }

        // A hidden column next to the block cannot be seen to be left behind: a visible one can.
        private static string HiddenBeside(IRange block)
        {
            IWorksheet sheet = block.Worksheet;
            var cells = (SpreadsheetGear.Advanced.Cells.IValues)sheet;
            IRange used = sheet.UsedRange;
            int bottom = Math.Min(block.Row + block.RowCount, used.Row + used.RowCount) - 1, last = used.Column + used.ColumnCount - 1;
            bool Holds(int column)
            {
                for (int row = block.Row; row <= bottom; row++) if (cells[row, column] != null) return true;
                return false;
            }
            var beside = new List<int>();
            for (int column = Math.Min(block.Column - 1, last); column >= 0 && HiddenCells.IsHidden(sheet, column); column--) if (Holds(column)) beside.Insert(0, column);
            for (int column = block.Column + block.ColumnCount; column <= last && HiddenCells.IsHidden(sheet, column); column++) if (Holds(column)) beside.Add(column);
            if (beside.Count == 0) return null;
            bool one = beside.Count == 1;
            return HiddenCells.Subject(Array.Empty<(int, int)>(), beside.ToArray()) + " hidden beside the cells that you selected, and " + (one ? "its" : "their") +
                " values will not move with the rows. To sort " + (one ? "it" : "them") + " too, choose Cancel, show " + (one ? "it" : "them") + " and select " + (one ? "it" : "them") + " with the block.";
        }

        private void SetControlFromParameter()
        {
            gridKeys.Rows.Clear();
            bool useHeaders = chkUseHeaders.Checked;
            DataTable dt = new();
            dt.Columns.Add("Offset", typeof(int));
            dt.Columns.Add("Name", typeof(string));
            dt.Rows.Add(-1, "<none>");
            range.WorkbookSet.WithLock(() =>
            {
                for (int col = 0; col < range.ColumnCount; col++)
                {
                    // Find the column name
                    string columnName = null;
                    if (useHeaders)
                    {
                        columnName = range[0, col].Text;
                    }
                    if (string.IsNullOrEmpty(columnName))
                    {
                        columnName = "Column " + Formatting.ToExcelColumnName(range.Column + col);
                    }

                    // Add the item to the drop-down
                    dt.Rows.Add(col, columnName);
                }
            });

            SortBy.DataSource = dt;
            SortBy.DisplayMember = "Name";

            // For each "real" item (i.e. not "<none>"), add a row to the UI
            for (int i = 1; i < SortBy.Items.Count; i++)
            {
                // Add a row for this column to the grid
                int newRow = gridKeys.Rows.Add();
                gridKeys.Rows[newRow].Cells[0].Value = i.ToString();
                gridKeys.Rows[newRow].Cells[1].Value = SortBy.Items[0];
                gridKeys.Rows[newRow].Cells[2].Value = "Low to high";
            }
        }

        #region IOkable Members

        void IOkable.OkClicked()
        {
            // Ignore any new incomplete row at the end of the grid while creating the array and iterating.  ASSUME: New row is always at the end.
            DataGridViewRow candidateNewRow = gridKeys.Rows[gridKeys.Rows.Count - 1];
            int newRowOffset = null == candidateNewRow.Cells[1].Value || null == candidateNewRow.Cells[2].Value ? -1 : 0;
            List<SortKey> keys = new();
            for (int i = 0; i < gridKeys.Rows.Count + newRowOffset; i++)
            {
                DataGridViewRow r = gridKeys.Rows[i];
                DataRowView candidate = (DataRowView)r.Cells[1].Value;
                int candidateKey = (int)candidate.Row[0];
                if (candidateKey >= 0)
                {
                    keys.Add(new SortKey(
                        candidateKey,
                        "High to low".Equals(r.Cells[2].Value) ? SpreadsheetGear.SortOrder.Descending : SpreadsheetGear.SortOrder.Ascending,
                        SortDataOption.Normal));
                }
            }

            range.WorkbookSet.WithLock(() =>
            {
                IRange dataRange = chkUseHeaders.Checked ? range.Range[1, 0, range.RowCount - 1, range.ColumnCount - 1] : range;
                SortCommand sortCommand = new(dataRange, keys.ToArray());
                workbookView.ActiveCommandManager.Execute(sortCommand);
                // sortCommand.Dispose(); must not be called, otherwise an Undo will fail as the command has already been disposed.
            });
        }

        #endregion

        private void chkUseHeaders_CheckedChanged(object sender, EventArgs e)
        {
            SetControlFromParameter();
        }

        private void gridKeys_DefaultValuesNeeded(object sender, DataGridViewRowEventArgs e)
        {
            // Fill in the row
            e.Row.Cells[0].Value = e.Row.Index + 1;
            e.Row.Cells[1].Value = SortBy.Items[0];
            e.Row.Cells[2].Value = "Low to high";
        }

        private void gridKeys_CellClick(object sender, DataGridViewCellEventArgs e)
        {
            gridKeys.BeginEdit(false);
            if (null != gridKeys.EditingControl && gridKeys.EditingControl is DataGridViewComboBoxEditingControl)
            {
                DataGridViewComboBoxEditingControl editingControl = (DataGridViewComboBoxEditingControl)gridKeys.EditingControl;
                if (editingControl.SelectedIndex == -1)
                    editingControl.SelectedIndex = 0;
                editingControl.DroppedDown = true;
            }
        }

        private void gridKeys_EditingControlShowing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            Control c = e.Control;
            if (c is DataGridViewComboBoxEditingControl)
            {
                DataGridViewComboBoxEditingControl dc = (DataGridViewComboBoxEditingControl)c;
                if (null == dc.Tag)
                {
                    dc.Tag = "event added";
                    dc.DropDownClosed += OnDropDownClosed;
                }
            }
        }

        private void OnDropDownClosed(object sender, EventArgs e)
        {
            DataGridViewComboBoxEditingControl ec = (DataGridViewComboBoxEditingControl)sender;
            ec.EditingControlDataGridView.EndEdit(DataGridViewDataErrorContexts.Commit);
            // ec.Tag = null;
            // ec.DropDownClosed -= OnDropDownClosed;
        }
    }

    internal class ColumnSort
    {
        public int ColumnOffset;
        public string ColumnName;

        public ColumnSort(int columnOffset, string columnName)
        {
            ColumnOffset = columnOffset;
            ColumnName = columnName;
        }

        public override string ToString()
        {
            return ColumnName;
        }
    }

    public sealed class DGVComboBoxItemColumn : DataGridViewComboBoxColumn
    {
        public DGVComboBoxItemColumn()
        {
            CellTemplate = new DGVComboBoxItemCell();
        }
    }

    public class DGVComboBoxItemCell : DataGridViewComboBoxCell
    {
        private PropertyDescriptor displayProp;

        private CurrencyManager ListManager
        {
            get
            {
                BindingMemberInfo bmi = new(base.DisplayMember);
                if (DataGridView != null)
                {
                    return (CurrencyManager)
                      DataGridView.BindingContext[DataSource, bmi.BindingPath];
                }
                return null;
            }
        }

        private PropertyDescriptor DisplayProp => displayProp ?? (displayProp = ListManager.GetItemProperties().Find(DisplayMember, true));

        protected override object GetFormattedValue(object value, int rowIndex, ref DataGridViewCellStyle cellStyle, TypeConverter valueTypeConverter, TypeConverter formattedValueTypeConverter, DataGridViewDataErrorContexts context)
        {
            if (value == null || value == cellStyle.DataSourceNullValue)
                return "";

            return base.GetFormattedValue(DisplayProp.GetValue(value),
              rowIndex, ref cellStyle, valueTypeConverter,
              formattedValueTypeConverter, context);
        }

        public override object ParseFormattedValue(object formattedValue, DataGridViewCellStyle cellStyle, TypeConverter formattedValueTypeConverter, TypeConverter valueTypeConverter)
        {
            foreach (object item in ListManager.List)
                if ((string)DisplayProp.GetValue(item) == (string)formattedValue)
                    return item;

            return base.ParseFormattedValue(formattedValue, cellStyle, formattedValueTypeConverter, valueTypeConverter);
        }
     }

    internal class SortCommand : CommandRange
    {
        private readonly SortKey[] _sortKeys;

        public SortCommand(IRange range, SortKey[] keys)
            : base(range)
        {
            _sortKeys = keys;
        }

        public override string DisplayText => "Sort";

        // The sort takes the comments and the links of the cells along, so Undo has to put them back too.
        protected override CommandRangeUndoFlags UndoFlags => CommandRangeUndoFlags.Formats | CommandRangeUndoFlags.Values
            | CommandRangeUndoFlags.Comments | CommandRangeUndoFlags.Hyperlinks;

        protected override bool Execute()
        {
            Range.Sort(SortOrientation.Rows, true, _sortKeys);
            return true;
        }
    }
}

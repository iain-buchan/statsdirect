using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Utilities;
using System;
using System.Text;

namespace StatsDirect.UI
{
    public class CellColumnSelection
    {
        public string WorkbookPath { get; set; }
        public string WorksheetName { get; set; }
        /// <summary>The grid column (from the grid's base - 0 for SpreadsheetGear)</summary>
        public int ColumnIndex { get; set; }
        /// <summary>The first grid row (from the grid's base - 0 for SpreadsheetGear)</summary>
        public int RowIndex { get; set; }
        /// <summary>The number of rows</summary>
        public int RowCount { get; set; }
        public string ColumnTitle { get { EnsureHasColumnTitleValues(); return columnTitle; } }
        public int DataRows { get { EnsureHasColumnTitleValues(); return dataRows; } }
        public int GridFirstDataRow { get { EnsureHasColumnTitleValues(); return gridFirstDataRow; } }
        public bool TitleIsInData { get { EnsureHasColumnTitleValues(); return titleIsInData; } }
        public bool WasFiltered { get { EnsureKnowsNonHiddenRowCount(); return nonHiddenRowCount < RowCount; } }

        public int NonHiddenRowCount { get { EnsureKnowsNonHiddenRowCount(); return nonHiddenRowCount; } }
        public int NonHiddenDataRowCount { get { EnsureKnowsNonHiddenDataRowCount(); return nonHiddenDataRowCount; } }

        // Things that are calculated at the same time as titles
        private bool hasColumnTitleValues;
        private string columnTitle;
        private int dataRows;
        private int gridFirstDataRow;
        private bool titleIsInData;
        private bool datesTypedAsTextAreData;
        private readonly IGetCells cellGetter;
        internal IGetCells CellGetter => cellGetter;

        // Things that are calculated at the same time as knowing how long the column really is
        private int nonHiddenRowCount = -1;
        private int nonHiddenDataRowCount = -1;
        private WorksheetNumericValues? cachedDataValues;
        private WorksheetNumericValues? cachedSelectedDataValues;
        private string[] cachedTextValues;
        private string[] cachedTexts;
        private string[] cachedFormulae;
        private object[,] cachedObjects;

        public CellColumnSelection(IGetCells cellGetter)
        {
            this.cellGetter = cellGetter;
        }

        /// <summary>The first rows of this column selection.</summary>
        internal CellColumnSelection FirstRows(int rows) => new(cellGetter)
        {
            WorkbookPath = WorkbookPath, WorksheetName = WorksheetName, ColumnIndex = ColumnIndex, RowIndex = RowIndex, RowCount = rows,
            datesTypedAsTextAreData = datesTypedAsTextAreData
        };

        private void EnsureHasColumnTitleValues()
        {
            if (!hasColumnTitleValues)
            {
                SetColumnTitleValues();
                hasColumnTitleValues = true;
            }
        }

        /// <summary>
        /// Finds the column title and sets other variables associated with this.
        /// Amends RowIndex to step past a column title if found.
        /// </summary>
        /// <param name="ccs"></param>
        /// <param name="dataRows">Filled in with the total number of visible and hidden DATA rows.  This may not be the same as the number of non-title rows, as there may be blanks between the titles and the data.</param>
        /// <param name="gridFirstDataRow">Filled in with the grid row index of the first non-title, non-missing data row.</param>
        /// <param name="gridColumn">Filled in with the grid column index of the column.</param>
        /// <param name="titleIsInData">true iff the title has been found within the data; false if the title is auto-generated.</param>
        private void SetColumnTitleValues()
        {
            string candidateTitle = string.Empty;
            titleIsInData = false;
            dataRows = RowCount;
            int candidateFirstGridRow = RowIndex;
            if (datesTypedAsTextAreData && TopIsDateTextAboveAnother())
            {
                // The selection was made without its title. Look for one above it, as for a date that is a number, but a date
                // typed as text is no title there either: the selection may be part of a longer column of them.
                for (int r = candidateFirstGridRow - 1; r >= Math.Max(0, candidateFirstGridRow - 2); r--)
                {
                    if (cellGetter.CanBeColumnTitle(r, ColumnIndex) && !IsDateText(cellGetter.GetCellText(r, ColumnIndex)))
                    {
                        candidateTitle = cellGetter.GetCellText(r, ColumnIndex).Trim();
                        if (candidateTitle.Length > 0)
                        {
                            gridFirstDataRow = candidateFirstGridRow;
                            titleIsInData = true;
                            columnTitle = SafeTitle(candidateTitle);
                            return;
                        }
                    }
                }
            }
            else if (cellGetter.CanBeColumnTitle(candidateFirstGridRow, ColumnIndex))
            {
                // Could be text, i.e. a title - let's find out
                candidateTitle = cellGetter.GetCellText(candidateFirstGridRow, ColumnIndex).Trim();
                if (candidateTitle.Length > 0)
                {
                    candidateFirstGridRow++;
                    dataRows--;
                }
                else
                {
                    // It's not numeric or text - look back up to two rows to see whether there's a title in there.
                    for (int r = candidateFirstGridRow - 1; r >= Math.Max(0, candidateFirstGridRow - 2); r--)
                    {
                        if (cellGetter.CanBeColumnTitle(r, ColumnIndex))
                        {
                            candidateTitle = cellGetter.GetCellText(r, ColumnIndex).Trim();
                            if (candidateTitle.Length > 0)
                            {
                                gridFirstDataRow = candidateFirstGridRow;
                                titleIsInData = true;
                                columnTitle = SafeTitle(candidateTitle);
                                return;
                            }
                        }
                    }
                }
            }
            else
            {
                // First row is numeric.  Look back up to two rows to see whether there's a title in there.
                for (int r = candidateFirstGridRow - 1; r >= Math.Max(0, candidateFirstGridRow - 2); r--)
                {
                    if (cellGetter.CanBeColumnTitle(r, ColumnIndex))
                    {
                        candidateTitle = cellGetter.GetCellText(r, ColumnIndex).Trim();
                        if (candidateTitle.Length > 0)
                        {
                            gridFirstDataRow = candidateFirstGridRow;
                            titleIsInData = true;
                            columnTitle = SafeTitle(candidateTitle);
                            return;
                        }
                    }
                }
            }

            // If the data block is half way down the column, or otherwise has no title, then grab row 0 entry i.e. a,b,c etc.
            if (candidateTitle.Length == 0)
                candidateTitle = cellGetter.GetColumnTitle(ColumnIndex).Trim();

            // Find the first data row - anything other than blank is fair game
            int skippedRows = 0;
            for (gridFirstDataRow = candidateFirstGridRow; gridFirstDataRow < candidateFirstGridRow + dataRows; gridFirstDataRow++)
            {
                if (!string.IsNullOrWhiteSpace(cellGetter.GetCellText(gridFirstDataRow, ColumnIndex)))
                    break;
                skippedRows++;
            }
            dataRows -= skippedRows;
            columnTitle = SafeTitle(candidateTitle);
        }

        /// <summary>
        /// Current policy: strip control characters, replace whitespace (any) with spaces.
        /// </summary>
        /// <param name="candidateTitle"></param>
        /// <returns></returns>
        private static string SafeTitle(string candidateTitle)
        {
            StringBuilder sb = new();
            foreach (char ch in candidateTitle)
            {
                if (char.IsWhiteSpace(ch))
                    sb.Append(' ');
                else if (!char.IsControl(ch))
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        internal IOrigin GetWorksheetOrigin(DataAcquisitionMode mode, bool titleIsInData, int originGroup)
        {
            WorksheetOrigin origin = new(WorkbookPath, WorksheetName, ColumnIndex, RowIndex, RowCount, mode, titleIsInData, WasFiltered, originGroup);
            // the cells as they are now, so that the operation can tell before it writes its results whether they have changed since
            origin.Source = RowCount > 0 ? cellGetter?.Source(ColumnIndex, RowIndex, RowIndex + RowCount - 1) : null;
            if (mode == DataAcquisitionMode.NumericPreserveRows && origin.WasFiltered)
            {
                int[] rows = cellGetter.GetVisibleRowIndices(ColumnIndex, RowIndex, RowIndex + RowCount - 1);
                // Match ReadSelectedNumericColumn: only a visible physical first row can be the selected title.
                int offset = titleIsInData && rows.Length > 0 && rows[0] == RowIndex ? 1 : 0;
                origin.DataRowIndices = offset == 0 ? rows : rows[offset..];
            }
            // These two readers take their values from consecutive rows from the first data row, whether the heading was the first
            // selected cell, was found above the selection or was absent. With no row hidden, that row places every value.
            if (mode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.Variant && !origin.WasFiltered)
                origin.FirstDataRow = GridFirstDataRow;
            return origin;
        }

        internal string[] GetTexts()
        {
            if (null == cachedTexts)
                (cachedTexts, nonHiddenRowCount) = cellGetter.GetCellTexts(ColumnIndex, RowIndex, RowIndex + RowCount - 1);
            return cachedTexts;
        }

        internal string[] GetTextValues()
        {
            if (null == cachedTextValues)
                (cachedTextValues, nonHiddenDataRowCount) = cellGetter.GetCellTexts(ColumnIndex, GridFirstDataRow, GridFirstDataRow + DataRows - 1);
            return cachedTextValues;
        }

        internal string GetFirstCellText()
        {
            return cellGetter.GetCellText(RowIndex, ColumnIndex);
        }

        /// <summary>For a selection of dates: text that reads as a date, above other such text, is the first date and not the
        /// title, as a date that is a number above other dates always was. Ten dates typed as text and selected without their
        /// title used to be read as nine, titled by the first. Text that is not a date, and a date typed as text above dates that
        /// are numbers, can still be the title. Call this before anything reads the column's title or its dates.</summary>
        internal void ReadDatesTypedAsTextAsData()
        {
            datesTypedAsTextAreData = true;
            hasColumnTitleValues = false;
        }

        /// <summary>The workbook was calculated after this selection was made, so its title and values are read again.</summary>
        internal void Recalculated()
        {
            hasColumnTitleValues = false;
            nonHiddenRowCount = nonHiddenDataRowCount = -1;
            cachedDataValues = cachedSelectedDataValues = null;
            cachedTextValues = cachedTexts = cachedFormulae = null;
            cachedObjects = null;
        }

        // Text is a date where the date selections read it as one (frmSpreadsheetGear.ToCellDateValue).
        private static bool IsDateText(object cell) => cell is string text && DateTime.TryParse(text, out _);

        private bool TopIsDateTextAboveAnother()
        {
            if (RowCount < 2 || !cellGetter.CanBeColumnTitle(RowIndex, ColumnIndex) || !IsDateText(cellGetter.GetCellText(RowIndex, ColumnIndex)))
                return false;
            // The rows in view; the first selected row is among them unless it is hidden.
            object[,] cells = GetObjects();
            for (int row = FirstSelectedRowIsVisible() ? 1 : 0; row < cells.GetLength(0); row++)
                if (IsDateText(cells[row, 0]))
                    return true;
            return false;
        }

        internal DateTime[] GetDateValues()
        {
            DateTime[] values;
            (values, nonHiddenDataRowCount) = cellGetter.GetCellDateValues(ColumnIndex, GridFirstDataRow, GridFirstDataRow + DataRows - 1);
            return values;
        }

        /// <summary>
        /// Note that this is DATA values, i.e. first data row (after titles) to last data row.
        /// </summary>
        internal double[] GetDataValues()
        {
            var read = ReadDataValues();
            read.RequireValidNumbers(ColumnIndex);
            return read.Values;
        }

        internal WorksheetNumericValues ReadDataValues()
        {
            var read = cachedDataValues ??= cellGetter.ReadNumericCells(ColumnIndex, GridFirstDataRow, GridFirstDataRow + DataRows - 1);
            nonHiddenDataRowCount = read.VisibleRows;
            return read;
        }

        /// <summary>The numeric values of the full selected visible range, without title or blank-row trimming.</summary>
        internal WorksheetNumericValues ReadSelectedDataValues()
        {
            var read = cachedSelectedDataValues ??= cellGetter.ReadNumericCells(ColumnIndex, RowIndex, RowIndex + RowCount - 1);
            nonHiddenRowCount = read.VisibleRows;
            return read;
        }

        /// <summary>Whether the physical first row of the selection is visible (the first visible row may be later).</summary>
        internal bool FirstSelectedRowIsVisible() => RowCount > 0 && cellGetter.GetCellObjects(ColumnIndex, RowIndex, RowIndex).Item2 > 0;

        internal string[] GetFormulae()
        {
            if (null == cachedFormulae)
                (cachedFormulae, nonHiddenRowCount) = cellGetter.GetCellFormulae(ColumnIndex, RowIndex, RowIndex + RowCount - 1);
            return cachedFormulae;
        }

        internal object[,] GetObjects()
        {
            if (null == cachedObjects)
                (cachedObjects, nonHiddenRowCount) = cellGetter.GetCellObjects(ColumnIndex, RowIndex, RowIndex + RowCount - 1);
            return cachedObjects;
        }

        internal string GetColumnTitle()
        {
            return cellGetter.GetColumnTitle(ColumnIndex);
        }

        internal bool TopIsFormattedLikeATitle()
        {
            return cellGetter.IsFormattedLikeATitle(ColumnIndex, RowIndex);
        }

        private void EnsureKnowsNonHiddenRowCount()
        {
            // If we don't know the count yet, looking at the raw object array is by far the cheapest way of finding out whether we've been filtered.
            if (nonHiddenRowCount < 0)
                GetObjects();
        }

        private void EnsureKnowsNonHiddenDataRowCount()
        {
            if (nonHiddenDataRowCount < 0)
                (_, nonHiddenDataRowCount) = cellGetter.GetCellObjects(ColumnIndex, GridFirstDataRow, GridFirstDataRow + DataRows - 1);
        }

    }
}

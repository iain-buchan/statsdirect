using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using SpreadsheetGear.Commands;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Utilities;
using SpreadsheetGear.Advanced.Cells;
using SpreadsheetGear;
using SpreadsheetGear.Windows.Forms;
using Color = System.Drawing.Color;
using SystemColors = System.Drawing.SystemColors;
using StatsDirect.R;
using StatsDirect.Templates;
using System.Globalization;

namespace StatsDirect.UI
{
    internal partial class frmSpreadsheetGear : StatsDirectForm, IGrid, IGetCells
    {
        /// <summary>
        /// While batching, a storage point for the data area we've most recently selected.
        /// </summary>
        private CellSelection mostRecentCellSelectionDuringBatch;
        private RDataFiles.Metadata rDataMetadata = new();
        /// <summary>The diagrams that StatsDirect 5.4.14 to 5.4.16 saved inside this workbook: read, shown by the Graphical Model Designer,
        /// and kept when the workbook is saved. Diagrams are now files of their own.</summary>
        internal GraphicalWorkbook GraphicalModels { get; private set; } = new();

        public frmSpreadsheetGear()
        {
            InitializeComponent();
            // See http://stackoverflow.com/questions/23637869/spreadsheetgear-for-winforms-paste-from-excel-removes-validation-on-target-cell - Tim Andersen's solution to adding a command manager to a workbook set.
            new ClipboardManglingCommandManager(workbookView.ActiveWorkbookSet);
            SdApplication.SoleInstance.EnsureBuiltInMenuItemsCanShowHelp(menuStrip);
            workbookView.WithLock(() =>
            {
                workbookView.ActiveWorkbook?.Close();
                string fontString = Properties.Settings.Default.DefaultWorkbookFont;
                if (null != fontString)
                {
                    using Font f = Utilities.Utilities.FontFromSaveString(fontString);
                    workbookView.ActiveWorkbookSet.DefaultFontName = f.Name;
                    workbookView.ActiveWorkbookSet.DefaultFontSize = f.SizeInPoints;
                }
                else
                {
                    workbookView.ActiveWorkbookSet.DefaultFontName = "Calibri";
                    workbookView.ActiveWorkbookSet.DefaultFontSize = 11;
                }
                workbookView.ActiveWorkbook = workbookView.ActiveWorkbookSet.Workbooks.Add();
            });
            workbookView.RangeSelectionChanged += (_, _) => WorkbookSelectionChanged?.Invoke(this, EventArgs.Empty);
        }

        private void frmSpreadsheetGear_FormClosing(object sender, FormClosingEventArgs e)
        {
            // If saving throws, DoOrWarn shows the error. The close must still be vetoed.
            bool alreadyCancelled = e.Cancel;
            e.Cancel = true;
            DoOrWarn(() =>
            {
                if (!AllowClose() || alreadyCancelled)
                    return;
                e.Cancel = false;
                SdApplication.SoleInstance.NoteFormClosing(this, e);
                // A window closed by itself goes at once (#806).  When the main window closes, a later window can still refuse, so
                // this one stays in place until the close is certain.
                if (e.CloseReason != CloseReason.MdiFormClosing)
                {
                    Visible = false;
                    MdiParent = null;
                }
            }, "Couldn't close form");
            if (e.Cancel) SdApplication.SoleInstance.NoteASubformCloseIsCancelled();
        }

        private void frmSpreadsheetGear_Activated(object sender, EventArgs e)
        {
            if (null != Tag)
                SdApplication.SoleInstance.NoteFormActivated((WindowInformation)Tag);
            tableLayoutPanel1.Visible = true;
        }

        private string[] distributedExampleSheets;

        // Automatic sharing covers the bundled workbook's public data and names only.
        internal bool IsDistributedExample => distributedExampleSheets is { } names && path == null
            && Text == DistributedExample.DisplayName
            && workbookView.WithLock(() => workbookView.ActiveWorkbook.Worksheets.Cast<IWorksheet>()
                .Select(sheet => sheet.Name).SequenceEqual(names));

        // Every typed entry comes through here before it is taken: from the cell, from the formula bar, and for a whole selection with Ctrl+Enter.
        private void workbookView_CellEndEdit(object sender, CellEndEditEventArgs e)
        {
            if (workbookView.WithLock(() => new DayFirstEntry(workbookView.ActiveWorkbookSet.Culture).InPlaceOf(e.Entry, e.ActiveCell.NumberFormat)) is { } entry)
                e.Entry = entry;
            MarkWorkbookEdited();
        }

        private void workbookView_RangeChanged(object sender, RangeChangedEventArgs e)
        {
            LearningVersion++;
            MarkWorkbookEdited();
        }

        private void MarkWorkbookEdited()
        {
            distributedExampleSheets = null;
            Dirty = true;
            WorkbookContentsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Save the active workbook if a path is already known; fall back to SaveAs if no path is known for this workbook.
        /// </summary>
        /// <returns>true if the save went OK, false if the save was cancelled</returns>
        internal override bool SaveContents()
        {
            if (string.IsNullOrEmpty(path))
                return SaveAsContents();

            if (new FileInfo(path).IsReadOnly)
                return SaveAsContents();
            if (System.IO.Path.GetExtension(path).Equals(".rds", StringComparison.OrdinalIgnoreCase) && workbookView.WithLock(() => workbookView.ActiveWorkbook.Worksheets.Count > 1))
                return SaveAsContents();

            try { return SaveWorkbookAs(path); }
            catch (WorkbookChangedException ex)
            {
                if (SdApplication.SoleInstance.MsgboxX(ex.Message + "\r\n\r\nSave a copy now?", MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning, "Workbook changed", false) != DialogResult.Yes)
                    return false;
                return SaveAsContents();
            }
        }

        private WorkbookSource savedVersion, protectedVersion;
        private string protectedSource;
        internal bool HasSource(string filename) =>
            savedVersion?.Matches(path, filename) == true || protectedVersion?.Matches(protectedSource, filename) == true;

        internal override void ClearBatchMode()
        {
            base.ClearBatchMode();
            mostRecentCellSelectionDuringBatch = null;
        }

        /// <summary>
        /// Request a filename from the user and save the active workbook.
        /// </summary>
        /// <returns>true if the save went OK, false if the save was cancelled</returns>
        internal override bool SaveAsContents()
        {
            // Unknown path, prompt for path to which to save
            saveFileDialog.Title = "Save " + Text + " as...";
            if (null == path)
            {
                saveFileDialog.FileName = ((WindowInformation)Tag).FriendlyName;
            }
            else
            {
                saveFileDialog.InitialDirectory = System.IO.Path.GetDirectoryName(path);
                saveFileDialog.FileName = System.IO.Path.GetFileName(path);
            }
            DialogResult result = saveFileDialog.ShowDialog(SdApplication.SoleInstance.DialogOwner);
            if (DialogResult.Cancel == result)
            {
                // User cancelled, failed save
                return false;
            }
            return SaveWorkbookAs(saveFileDialog.FileName);
        }

        private bool SaveWorkbookAs(string destination)
        {
            string extension = System.IO.Path.GetExtension(destination).ToLowerInvariant();
            if (protectedVersion?.Matches(protectedSource, destination) == true)
                throw new IOException("This R file contains data or attributes that the grid cannot save. Choose a different file name.");
            if (MdiParent?.MdiChildren.OfType<frmSpreadsheetGear>().Any(grid => grid != this && grid.HasSource(destination)) == true)
                throw new IOException("That workbook is open in another window. Choose another file name.");

            var expected = savedVersion?.Matches(path, destination) == true ? savedVersion : null;
            var chosen = expected == null ? new ChosenName(destination) : null;
            return workbookView.WithLock(() =>
            {
                var book = workbookView.ActiveWorkbook;
                bool wholeDocument = extension != ".rds" || book.Worksheets.Count == 1;
                // A document that moves to another format would leave behind the diagrams that an earlier version saved
                // in it. One sheet of several exported to an RDS file leaves the workbook and its diagrams as they are.
                if (GraphicalModels.HasModels && extension != ".xlsx" && wholeDocument)
                    throw new IOException("This workbook contains graphical models. Choose Excel Workbook (.xlsx) to keep them and their column links.");
                if (RDataFiles.IsRData(extension) && book.WorkbookSet.Calculation != SpreadsheetGear.Calculation.Automatic)
                    book.WorkbookSet.Calculate();   // formula cells go to R with their current results, as F9 gives them
                var revision = LearningVersion;
                WorkbookSource written = DocumentWrite.SaveWorkbook(destination, temp =>
                {
                    if (RDataFiles.IsRData(extension))
                        RDataFiles.Write(book, workbookView.ActiveWorksheet, temp, rDataMetadata, RDataFiles.Executable(), workbookView);
                    else
                    {
                        FileFormat format = extension switch
                        {
                            ".xlsx" => FileFormat.OpenXMLWorkbook,
                            ".xlsm" => FileFormat.OpenXMLWorkbookMacroEnabled,
                            ".xls" => FileFormat.Excel8,
                            _ => throw new InvalidOperationException("Choose an Excel, RDS or RData filename.")
                        };
                        // The staged file may already exist, holding the document's own access rules (R5)
                        using var stream = new FileStream(temp, FileMode.Create,
                            GraphicalModels.HasModels ? FileAccess.ReadWrite : FileAccess.Write, FileShare.None);
                        book.SaveToStream(stream, format);
                        if (GraphicalModels.HasModels)
                            GraphicalModels.Write(stream, book, System.IO.Path.GetFileName(destination));
                    }
                    if (LearningVersion != revision || workbookView.ActiveWorkbook != book)
                        throw new IOException("The workbook changed during the save. Please save it again.");
                }, expected, chosen);

                if (wholeDocument)
                {
                    bool wasExample = distributedExampleSheets != null;
                    distributedExampleSheets = null;
                    savedVersion = written;
                    Path = destination;
                    book.FullName = destination;
                    Dirty = false;
                    if (wasExample) WorkbookContentsChanged?.Invoke(this, EventArgs.Empty);
                }
                SdApplication.SoleInstance.NoteRecentFile(destination, true);
                // A one-sheet export cannot satisfy a request to save/close a multi-sheet workbook.
                return wholeDocument;
            });
        }

        public override bool OpenFile(string filename, bool isTempFile, string nameToDisplay)
        {
            string extension = System.IO.Path.GetExtension(filename).ToLowerInvariant();
            string rExecutable = RDataFiles.IsRData(extension) ? RDataFiles.Executable() : null;
            bool track = !isTempFile && !SpreadsheetFiles.Imported(extension);
            // Excel keeps a workbook it has open locked against writing, so read it without denying others write access.
            using var original = track ? new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : null;
            var openedVersion = track ? new WorkbookSource(original) : null;
            // Use the same file handle for the package and its named worksheet
            // references. Keep the ordinary import path for other formats.
            bool package = extension is ".xlsx" or ".xlsm" or ".xltx" or ".xltm";
            using var temporary = original == null && package ? new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete) : null;
            var input = original ?? temporary;
            var models = new GraphicalWorkbook();
            if (extension == ".xlsx" && input != null)
            {
                input.Position = 0;
                if (input.ReadByte() == 'P' && input.ReadByte() == 'K') models = GraphicalWorkbook.Open(input);
                input.Position = 0;
            }
            using var ordinary = package ? TableFormulas.Read(input) : null;
            return workbookView.WithLock(() =>
            {
                var old = workbookView.ActiveWorkbook;
                var metadata = new RDataFiles.Metadata();
                bool isBundledExample = isTempFile && nameToDisplay == DistributedExample.DisplayName
                    && string.Equals(System.IO.Path.GetFullPath(filename), DistributedExample.BundledPath, StringComparison.OrdinalIgnoreCase);
                IWorkbook wb = null;
                distributedExampleSheets = null;
                if (isBundledExample)
                {
                    // Open the verified bytes through the same handle.
                    using var stream = File.OpenRead(filename);
                    if (DistributedExample.Matches(stream))
                    {
                        stream.Position = 0;
                        wb = workbookView.ActiveWorkbookSet.Workbooks.OpenFromStream(stream);
                    }
                    isBundledExample = wb != null;
                }
                if (wb == null && (models.HasModels || ordinary != null))
                {
                    wb = workbookView.ActiveWorkbookSet.Workbooks.OpenFromStream((Stream)ordinary ?? input);
                    if (!isTempFile) wb.FullName = System.IO.Path.GetFullPath(filename);
                }
                wb ??= rExecutable != null ? RDataFiles.Read(workbookView.ActiveWorkbookSet, filename, rExecutable, out metadata, workbookView) : SpreadsheetFiles.Open(workbookView.ActiveWorkbookSet, filename, DelimitedData.Choose);
                GraphicalModels = models;
                rDataMetadata = metadata;
                bool incomplete = rExecutable != null && RDataFiles.LastWarnings.Length > 0;
                bool imported = SpreadsheetFiles.Imported(extension) || incomplete;
                protectedSource = incomplete ? filename : null;
                protectedVersion = incomplete ? openedVersion : null;
                savedVersion = incomplete ? null : openedVersion;
                Path = !isTempFile && !imported ? filename : null;
                if (null != wb)
                { workbookView.ActiveWorkbook = wb; old?.Close(); }
                if (rExecutable != null && !isTempFile) wb.FullName = System.IO.Path.GetFullPath(filename);
                if (isTempFile && null != nameToDisplay)
                    SetUnsavedName(nameToDisplay);
                if (imported) SetUnsavedName(System.IO.Path.GetFileName(filename));
                if (isBundledExample)
                    distributedExampleSheets = wb.Worksheets.Cast<IWorksheet>().Select(sheet => sheet.Name).ToArray();
                if (incomplete)
                    SdApplication.SoleInstance.MsgboxX("Opened the supported R tables. Save your changes as a separate copy to keep the original R file intact.\r\n\r\nSkipped: " + RDataFiles.LastWarnings, MessageBoxButtons.OK, MessageBoxIcon.Information, "Open R data", true);
                if (wb != null) WorkbookContentsChanged?.Invoke(this, EventArgs.Empty);
                return null != wb;
            });
        }

        bool IGrid.Dirty => Dirty;

        object[,] IGrid.GetValues(int top, int left, int bottom, int right)
        {
            return workbookView.WithLock(() =>
            {
                object val = workbookView.ActiveWorksheet.Cells[top, left, bottom, right].Value;
                if (null != val && val.GetType().IsArray)
                    return (object[,])val;
                return new[,] { { val } };
            });
        }

        string IGrid.ActiveWorksheetName
        {
            get
            {
                return workbookView.WithLock(() => workbookView.ActiveWorksheet.Name);
            }
        }

        string IGrid.WorkbookPath
        {
            get
            {
                return workbookView.WithLock(() => workbookView.ActiveWorkbook.FullName);
            }
        }

        void IGrid.SetValues(int top, int left, object[,] values)
        {
            int rowsMinusOne = values.GetUpperBound(0) - values.GetLowerBound(0);
            int colsMinusOne = values.GetUpperBound(1) - values.GetLowerBound(1);
            workbookView.WithLock(() => workbookView.ActiveWorksheet.Cells[top, left, top + rowsMinusOne, left + colsMinusOne].Value = values);
            Dirty = true;
        }

        void IGrid.Refill(List<IVariable> variables)
        {
            List<WorksheetOrigin> origins = new();
            foreach (IVariable variable in variables)
                origins.Add((WorksheetOrigin)variable.Origin);
            DataFrame refilledFrame = ReadColumns(origins, true);
            if (null == refilledFrame)
                throw new Exception("Cannot refill frame; have you deleted some variables?");
            if (refilledFrame.VariableCount != variables.Count)
                throw new Exception("Cannot refill frame as the number of variables present in the workbook \"" + origins[0].WorkbookPath + "\" appears to differ now.");
            for (int i = 0; i < refilledFrame.VariableCount; i++)
                variables[i].StealDataFrom(refilledFrame.Variables[i]);
        }

        DataFrame IGrid.ReadColumns(IList<WorksheetOrigin> origins) => ReadColumns(origins, false);

        /// <summary>
        /// The columns at the given origins, read as the analysis read them (the first origin's mode and title setting).  For a refill a
        /// selection that has grown is taken whole; for the R script of a result the recorded rows are taken exactly.
        /// </summary>
        private DataFrame ReadColumns(IList<WorksheetOrigin> origins, bool expand)
        {
            CalculateIfManual();
            CellSelection revisedCellSelection = new() { ReadAgain = !expand };

            foreach (WorksheetOrigin worksheetOrigin in origins)
            {
                // Set the active worksheet
                workbookView.ActiveWorkbookSet.WithLock(() =>
                {
                    string sheetName = worksheetOrigin.WorksheetName;
                    IWorksheet worksheet = workbookView.ActiveWorkbook.Worksheets[sheetName];
                    bool succeeded = null != worksheet;
                    if (!succeeded)
                        throw new Exception("Cannot refill variable as the worksheet \"" + worksheetOrigin.WorksheetName + "\" in workbook \"" + worksheetOrigin.WorkbookPath + "\" no longer exists.");
                    workbookView.ActiveSheet = worksheet;
                });

                CellColumnSelection cellColumnSelection = new(this) { ColumnIndex = worksheetOrigin.Column, RowCount = worksheetOrigin.Rows, RowIndex = worksheetOrigin.TopRow };
                if (expand)
                    MaybeExpandCellColumnSelection(cellColumnSelection);
                revisedCellSelection.ColumnSelections.Add(cellColumnSelection);
                // the longest range of any column, as the acquisition counted it: a category frame is read into a buffer of that many rows
                revisedCellSelection.LongestRowCount = Math.Max(revisedCellSelection.LongestRowCount, cellColumnSelection.RowCount);
            }
            return ProcessRecordedColumns(revisedCellSelection, origins, ((WindowInformation)Tag).FriendlyName);
        }

        /// <summary>Read recorded ranges with their own selected-title decisions when row alignment is required.</summary>
        internal static DataFrame ProcessRecordedColumns(CellSelection selection, IList<WorksheetOrigin> origins, string frameName)
        {
            WorksheetOrigin first = origins[0];
            if (first.Mode != DataAcquisitionMode.NumericPreserveRows)
                return CellArrayProcessor.ProcessCellArray(selection, first.Mode, 0, true, first.HasTitle, first.OriginGroup, frameName);

            DataFrame frame = new() { Name = frameName };
            for (int index = 0; index < origins.Count; index++)
            {
                // A replicate selection may include its header while another begins at its first data row.
                // Reusing the first column's HasTitle would discard a real observation from the latter on replay.
                CellColumnSelection column = selection.ColumnSelections[index];
                WorksheetOrigin origin = origins[index];
                // The UI reconstructs these selections from coordinates; retain their recorded source on the new origins.
                column.WorkbookPath = origin.WorkbookPath;
                column.WorksheetName = origin.WorksheetName;
                CellSelection one = new() { LongestRowCount = column.RowCount };
                one.ColumnSelections.Add(column);
                DataFrame read = CellArrayProcessor.ProcessCellArray(one, origin.Mode, 0, true, origin.HasTitle, origin.OriginGroup, frameName);
                if (read == null)
                    return null;
                foreach (IVariable variable in read.Variables)
                    frame.Variables.Add(variable);
            }
            return frame;
        }

        /// <summary>
        /// If the selection was previously shorter, but there is now more data in the column, expand it.
        /// </summary>
        /// <param name="cellColumnSelection"></param>
        private void MaybeExpandCellColumnSelection(CellColumnSelection cellColumnSelection)
        {
            const int PROBE_ROWS = 1000; // This many rows will be examined for new data in each iteration

            // If there's more contiguous data below the selection, include it in the selection.  Stop as soon as there's a blank cell.
            Area usedArea = ((IGrid)this).UsedArea;
            int lastUsedRow = usedArea.Bottom;
            int probeTop = cellColumnSelection.RowIndex + cellColumnSelection.RowCount;
            int probeBottom = Math.Min(probeTop + PROBE_ROWS - 1, lastUsedRow);
            while (probeTop <= probeBottom)
            {
                (object[,] probe, int nonHiddenRowCount) = GetCellObjects(cellColumnSelection.ColumnIndex, probeTop, probeBottom);
                for (int offset = 0; offset < nonHiddenRowCount; offset++)
                {
                    object value = probe[offset, 0];
                    if (null == value)
                    {
                        int lastRowWithContents = probeTop + offset - 1;
                        cellColumnSelection.RowCount = lastRowWithContents - cellColumnSelection.RowIndex + 1;
                        return;
                    }
                }
                probeTop = probeBottom + 1;
                probeBottom = Math.Min(probeTop + PROBE_ROWS - 1, lastUsedRow);
            }
        }

        void IGrid.WriteDataFrame(DataFrame frame, bool isFormulae, string missingIndicator, RelativePosition writePosition)
        {
            // We can get blank frames passed in; handle this by doing nothing.
            if (frame.VariableCount <= 0)
                return;

            if (writePosition == RelativePosition.ReplaceSelection && frame is SearchedCells searched && WereReadHere(searched))
            {
                ReplaceSearchedCells(searched);
                return;
            }

            workbookView.WithLock(() =>
            {
                IWorksheet worksheet = workbookView.ActiveWorksheet;
                IRange usedRange = worksheet.UsedRange;
                int firstFreeColumn = usedRange.Column + usedRange.ColumnCount;
                // Don't believe the free columns - there may be more space!
                while (firstFreeColumn > 0)
                {
                    bool allBlank = true;
                    for (int r = usedRange.Row; r < usedRange.Row + usedRange.RowCount; r++)
                    {
                        if (null != worksheet.Cells[r, firstFreeColumn - 1].Value)
                        {
                            allBlank = false;
                            break;
                        }
                    }
                    if (!allBlank)
                        break;
                    firstFreeColumn--;
                }
                int availableColumns = workbookView.ActiveWorksheet.Cells.ColumnCount;
                if (availableColumns - firstFreeColumn < frame.Variables.Count)
                    throw new Exception("No room to write output data on the sheet");

                // If any variable has a title, leave a title row.
                int offsetForTitles = 0;
                foreach (IVariable v in frame.Variables)
                {
                    if (null != v.Title)
                    {
                        offsetForTitles = 1;
                        break;
                    }
                }

                // Work out the first column we're going to insert into, moving the existing contents out of the way if we're inserting in existing data
                int firstColumnOfData;
                bool shouldMove = false;
                // Beside the selection as it is read: all of its areas, and not the cell where the cursor stood before ranges were added to it with Ctrl
                int[] selected = SelectedAreas.Columns(workbookView.RangeSelection);
                int[] replaced = null;
                switch (writePosition)
                {
                    case RelativePosition.FirstColumn:
                        firstColumnOfData = 0;
                        // Move existing contents out of the way
                        shouldMove = true;
                        break;
                    case RelativePosition.BeforeSelection:
                        // The first column is the first column of the current selection
                        firstColumnOfData = selected.Min();
                        // Move existing contents out of the way
                        shouldMove = true;
                        break;
                    case RelativePosition.ReplaceSelection:
                        // The first column is the first column of the current selection
                        firstColumnOfData = selected[0];
                        // Destroy existing contents
                        // Of columns that were selected apart, each result takes the place of one, in the order in which an analysis takes them.
                        // What lies between them was not selected, nor was a hidden column, and stays; results beyond them follow the last.
                        int[] shown = selected.Where(c => !worksheet.Cells[0, c].EntireColumn.Hidden).ToArray();
                        if (shown.Length == 0)
                            throw new TemplateOperationCancelledException("The selected columns are hidden. Choose a visible column for the results.", "Worksheet results");
                        if (shown.Length != selected.Length || !shown.SequenceEqual(Enumerable.Range(selected[0], shown.Length))
                            || (frame.VariableCount > shown.Length && SelectedAreas.Block(workbookView.RangeSelection) == null))
                            replaced = shown.Take(frame.VariableCount).ToArray();
                        break;
                    case RelativePosition.AfterSelection:
                        // The first column is just past the current selection
                        firstColumnOfData = selected.Max() + 1;
                        // Move existing contents out of the way
                        shouldMove = true;
                        break;
                    case RelativePosition.LastColumn:
                        firstColumnOfData = firstFreeColumn;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(writePosition), writePosition, "Unknown write position");
                }

                int[] columns = replaced == null ? Enumerable.Range(firstColumnOfData, frame.VariableCount).ToArray()
                    : replaced.Concat(Enumerable.Range(selected.Max() + 1, frame.VariableCount - replaced.Length)).ToArray();
                int lastRow = usedRange.Row + usedRange.RowCount + offsetForTitles - 1;
                IRange range = worksheet.Range[0, columns.Min(), lastRow, columns.Max()];
                IRange moved = shouldMove ? range : replaced == null || replaced.Length == columns.Length ? null : worksheet.Range[0, selected.Max() + 1, lastRow, columns.Max()];
                if (writePosition == RelativePosition.ReplaceSelection)
                    CheckReplacement(worksheet, lastRow, replaced ?? columns);
                workbookView.ActiveCommandManager.Execute(new WriteDataFrameCommand(this, frame, isFormulae, missingIndicator, range, columns, moved, offsetForTitles));
                workbookView.Focus();
            });
        }

        private bool WereReadHere(SearchedCells searched)
        {
            string sheet = workbookView.WithLock(() => workbookView.ActiveWorksheet.Name);
            return searched.Variables.All(v => v.Origin is WorksheetOrigin origin && origin.WorksheetName == sheet && origin.WorkbookPath == ((IGrid)this).WorkbookPath);
        }

        /// <summary>
        /// Puts the result of a search back where it was read. Only the cells that matched are changed, or, if those are deleted, the ones below
        /// them in the selection, which move up. Everything else keeps its value or its formula: the rest of the columns, headings, hidden rows and,
        /// in a search for numbers, text and blank cells.
        /// </summary>
        private void ReplaceSearchedCells(SearchedCells searched)
        {
            const string caption = "Search and Replace";
            // Each column would lose the cells of rows that were not selected in it.
            if (searched.DeletesRows && searched.Variables.Select(v => (WorksheetOrigin)v.Origin).Select(origin => (origin.TopRow, origin.Rows)).Distinct().Count() > 1)
                throw new TemplateOperationCancelledException("Rows can only be deleted if the same rows are selected in every column. Select the columns again.", caption);
            workbookView.WithLock(() =>
            {
                IWorksheet worksheet = workbookView.ActiveWorksheet;
                List<(int row, int column, object value)> changes = new();
                // The visible rows of the values that were read, for each column
                int[][] rows = searched.Variables.Select(v =>
                {
                    WorksheetOrigin origin = (WorksheetOrigin)v.Origin;
                    CellColumnSelection column = new(this) { ColumnIndex = origin.Column, RowIndex = origin.TopRow, RowCount = origin.Rows };
                    int first = origin.Mode == DataAcquisitionMode.TextNoTitles ? origin.TopRow : column.GridFirstDataRow;
                    return ((IGetCells)this).GetVisibleRowIndices(origin.Column, first, origin.TopRow + origin.Rows - 1);
                }).ToArray();
                // Rows are deleted from the first one with a value in any of the columns: a blank cell under a heading moves with its row
                HashSet<int> deleted = new();
                int top = int.MaxValue, bottom = -1;
                if (searched.DeletesRows)
                    for (int v = 0; v < rows.Length; v++)
                    {
                        int read = searched.Matched[v].Length;
                        if (read == 0)
                            continue;
                        top = Math.Min(top, rows[v][0]);
                        bottom = Math.Max(bottom, rows[v][read - 1]);
                        for (int i = 0; i < read; i++)
                            if (searched.Matched[v][i])
                                deleted.Add(rows[v][i]);
                    }
                for (int v = 0; v < rows.Length; v++)
                {
                    int columnIndex = ((WorksheetOrigin)searched.Variables[v].Origin).Column;
                    bool[] matched = searched.Matched[v];
                    if (!searched.Deletes)
                    {
                        for (int i = 0; i < matched.Length; i++)
                            if (matched[i])
                                changes.Add((rows[v][i], columnIndex, searched.Variables[v].DataAsObject(i)));
                        continue;
                    }
                    int[] places = searched.DeletesRows && deleted.Count > 0 ? ((IGetCells)this).GetVisibleRowIndices(columnIndex, top, bottom) : rows[v][..matched.Length];
                    int next = 0;
                    for (int i = 0; i < places.Length; i++)
                    {
                        if (searched.DeletesRows ? deleted.Contains(places[i]) : matched[i])
                            continue;
                        if (next != i)
                        {
                            IRange moving = worksheet.Cells[places[i], columnIndex];
                            // A formula that moves can refer to cells that move with it or to others that stay: its number alone would replace it.
                            if (moving.HasFormula)
                                throw new TemplateOperationCancelledException("Cells with formulas would have to move up, and this command can not move them. "
                                    + "Select columns without formulas below the cells to delete, or replace the values with \"\" instead of deleting them.", caption);
                            changes.Add((places[next], columnIndex, moving.Value));
                        }
                        next++;
                    }
                    for (; next < places.Length; next++)
                        changes.Add((places[next], columnIndex, null));
                }
                if (changes.Count == 0)
                    return;
                if (changes.Any(c => worksheet.Cells[c.row, c.column].HasArray))
                    throw new TemplateOperationCancelledException("Cells of an array formula can not be changed one by one. Choose other cells.", caption);
                if (changes.Any(c => worksheet.Cells[c.row, c.column].MergeCells))
                    throw new TemplateOperationCancelledException("The results would replace part of a merged cell. Choose other cells or unmerge the cells first.", caption);
                IRange range = worksheet.Range[0, changes.Min(c => c.column), changes.Max(c => c.row), changes.Max(c => c.column)];
                workbookView.ActiveCommandManager.Execute(new ReplaceSearchedCellsCommand(this, range, changes));
            });
            workbookView.Focus();
        }

        private class VariableInsertionVisitor : IVariableVisitor
        {
            public int Column { get; set; }
            public bool IsFormulae { get; set; }
            public string MissingIndicator { get; set; }
            public int OffsetForTitles { get; set; }
            public IValues Values { get; set; }

            public void Visit(GenericVariable<bool> variable)
            {
                bool[] data = variable.Data;
                if (null != data)
                {
                    for (int i = 0; i < data.Length; i++)
                        Values.SetNumber(i + OffsetForTitles, Column, data[i] ? 1 : 0);
                }
            }

            public void Visit(DoubleVariable variable)
            {
                double[] data = variable.Data;
                if (null != data)
                {
                    for (int i = 0; i < data.Length; i++)
                        if (Constant.MISSING == data[i] || double.IsNaN(data[i]))
                            Values.SetText(i + OffsetForTitles, Column, MissingIndicator);
                        else
                            Values.SetNumber(i + OffsetForTitles, Column, data[i]);
                }
            }

            public void Visit(GenericVariable<object> variable)
            {
                object[] data = variable.Data;
                if (null != data)
                {
                    for (int i = 0; i < data.Length; i++)
                        if (data[i] is double val)
                        {
                            if (Constant.MISSING == val || double.IsNaN(val))
                                Values.SetText(i + OffsetForTitles, Column, MissingIndicator);
                            else
                                Values.SetNumber(i + OffsetForTitles, Column, val);
                        }
                        else if (data[i] is bool)
                            Values.SetLogical(i + OffsetForTitles, Column, (bool)data[i]);
                        else if (null == data[i])
                            Values.Clear(i + OffsetForTitles, Column);
                        else
                            Values.SetText(i + OffsetForTitles, Column, data[i].ToString());
                }
            }

            public void Visit(StringVariable variable)
            {
                string[] data = variable.Data;
                for (int i = 0; i < data.Length; i++)
                {
                    string value = data[i] ?? string.Empty;
                    if (IsFormulae && value.Length > 0)
                    {
                        try
                        {
                            Values.SetFormula(i + OffsetForTitles, Column, value);
                        }
                        catch (ArgumentException)
                        {
                            // Almost certainly trying to set something that's not legal as a formula.  Try it as text instead.
                            Values.SetText(i + OffsetForTitles, Column, value);
                        }
                    }
                    else
                    {
                        Values.SetText(i + OffsetForTitles, Column, value);
                    }
                }
            }

            public void Visit(GenericVariable<DateTime> variable)
            {
                DateTime[] data = variable.Data;
                if (null != data)
                {
                    for (int i = 0; i < data.Length; i++)
                        if (DateTime.MinValue == data[i])
                            Values.SetText(i + OffsetForTitles, Column, MissingIndicator);
                        else
                            Values.SetNumber(i + OffsetForTitles, Column, data[i].ToOADate());
                }
                // TODO: Set date formatting for range
            }

            public void Visit(ClassifierVariable variable)
            {
                double[] data = variable.Data;
                if (null != data)
                {
                    for (int i = 0; i < data.Length; i++)
                        Values.SetText(i + OffsetForTitles, Column,
                                       Constant.MISSING == data[i]
                                           ? MissingIndicator
                                           : variable.Groups[(int)data[i]].Label);
                }
            }
        }

        // Check every run before moving or clearing anything. The command manager cannot undo a command
        // that failed part way through because a later run cut across a merged cell or an array formula.
        private static void CheckReplacement(IWorksheet sheet, int lastRow, int[] columns)
        {
            foreach (var (first, last) in ColumnRuns(columns))
            {
                IRange area = sheet.Range[0, first, lastRow, last];
                if (area.EntireMergeArea.ColumnCount != area.ColumnCount)
                    throw new TemplateOperationCancelledException("The results would replace part of a merged cell. Choose another location or unmerge the cells first.", "Worksheet results");
                // Only arrays crossing a boundary of this run can be split. The range covers every used row.
                CheckArrays(first);
                if (last != first) CheckArrays(last);
                void CheckArrays(int column)
                {
                    IRange edge = sheet.Range[0, column, lastRow, column];
                    if (edge.HasArrayDefined && !edge.HasArray) return;
                    for (int row = 0; row <= lastRow; row++)
                    {
                        IRange cell = sheet.Cells[row, column];
                        if (!cell.HasArray) continue;
                        IRange array = cell.CurrentArray;
                        if (array.Column < first || array.Column + array.ColumnCount - 1 > last)
                            throw new TemplateOperationCancelledException("The results would replace part of an array formula. Choose another location.", "Worksheet results");
                        row = array.Row + array.RowCount - 1;
                    }
                }
            }
        }

        private static IEnumerable<(int first, int last)> ColumnRuns(int[] columns)
        {
            for (int v = 0, first = 0; v < columns.Length; v++)
                if (v == columns.Length - 1 || columns[v + 1] != columns[v] + 1)
                {
                    yield return (columns[first], columns[v]);
                    first = v + 1;
                }
        }

        /// <param name="range">The rows and columns from the first column written to the last</param>
        /// <param name="columns">The column of each variable</param>
        private void WriteDataFrameInternal(DataFrame frame, bool isFormulae, string missingIndicator, IRange range, int[] columns, int offsetForTitles)
        {
            workbookView.WithLock(() =>
            {
                // The sheet of the range, which is the active sheet at the first write and may not be at a redo
                IWorksheet worksheet = range.Worksheet;
                IValues values = (IValues)worksheet;
                // Each run of neighbouring columns, as an address
                List<string> runs = new();
                foreach (var (first, last) in ColumnRuns(columns))
                {
                    worksheet.Range[0, first, range.RowCount - 1, last].ClearContents();
                    runs.Add(worksheet.Range[0, first, frame.MaxRows + offsetForTitles - 1, last].Address);
                }

                // Now do the inserts.  Frames may contain any types of variables.
                for (int v = 0; v < frame.VariableCount; v++)
                {
                    IVariable variable = frame.Variables[v];
                    string title = variable.Title;
                    if (null != title)
                        values.SetText(0, columns[v], title);
                    variable.Accept(new VariableInsertionVisitor { Column = columns[v], IsFormulae = isFormulae, OffsetForTitles = offsetForTitles, MissingIndicator = missingIndicator, Values = values });
                }
                worksheet.Cells[string.Join(",", runs)].Select();
                foreach (string run in runs)
                {
                    worksheet.Cells[run].NumberFormat = string.Empty;
                    worksheet.Cells[run].Columns.AutoFit();
                }
                Dirty = true;
            });
        }

        Area IGrid.UsedArea
        {
            get
            {
                return workbookView.WithLock(() =>
                {
                    IRange rawRange = workbookView.ActiveWorksheet.UsedRange;
                    return IRangeToArea(this, rawRange);
                });
            }
        }

        Range IGrid.Selection
        {
            get
            {
                IRange rawSelection = workbookView.RangeSelection;
                IGrid grid = this;
                IList<Area> areas = new List<Area>(rawSelection.AreaCount);
                foreach (IRange range in rawSelection.Areas)
                    areas.Add(IRangeToArea(grid, range));
                return new Range(areas);
            }
            set
            {
                if (value.Areas.Count > 0)
                {
                    Area area = value.Areas[0];
                    IWorksheet worksheet = workbookView.ActiveWorksheet;
                    IRange newDataRange = worksheet.Range[area.Top, area.Left, area.Bottom, area.Right];
                    workbookView.WithLock(() =>
                    {
                        newDataRange.Select();
                    });
                }
            }
        }

        bool IGrid.HasSelection()
        {
            IRange rawSelection = workbookView.RangeSelection;
            return rawSelection.AreaCount > 1 || !SelectedAreas.IsCell(rawSelection);
        }

        public void ClearSelection()
        {
            workbookView.WithLock(() => workbookView.ActiveCell.Select());
        }

        private static Area IRangeToArea(IGrid grid, IRange range)
        {
            return new Area(grid, range.Row, range.Column, range.Row + range.RowCount - 1, range.Column + range.ColumnCount - 1, SelectedAreas.IsCell(range));
        }

        private static void DoOrWarn(Action func, string explanation)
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
                SdApplication.SoleInstance.FriendlyError(explanation, ex, false);
            }
#endif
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

        private void closeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(Close, "Couldn't close workbook");
        }

        private void saveToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(() => SaveContents(), "Couldn't save workbook");
        }

        private void saveAsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(() => SaveAsContents(), "Couldn't save workbook");
        }

        private class CellSelectionResult
        {
            public CellSelection CellSelection { get; set; }
            /// <summary>If true, the user cancelled the selection</summary>
            public bool UserCancelled { get; set; }
            /// <summary>If true, the user changed from selecting groups by column to by identifier, or vice versa</summary>
            public bool WasPivoted { get; set; }
            /// <summary>The other worksheet window that the user went to and selected in, or null</summary>
            public frmSpreadsheetGear Elsewhere { get; set; }
        }

        private frmSpreadsheetGear selectedIn;
        internal frmSpreadsheetGear SelectedIn => selectedIn ?? this;

        /// <summary>
        /// Returns the user's cell selections within the active worksheet, or null if the user declined to select anything.
        /// </summary>
        /// <param name="minimumColumns">The smallest acceptable number of columns</param>
        /// <param name="maximumColumns">The largest acceptable number of columns</param>
        /// <param name="selectionMessage">The prompt for the user (column numbers will be appended if required)</param>
        /// <param name="cancelButtonLabel">If non-null, the cancel button will take this label</param>
        /// <param name="allowUserToPivot">If true, the user is prompted for groups by column / groups by identifier.  If false, the user is not prompted.</param>
        /// <param name="selectionWasDefaulted">If true, there's already a selection on the sheet but the user *must* interact to confirm it.  If false, if there's a selection we'll take it.</param>
        /// <returns>the user's cell selections within the active worksheet, or null if the user declined to select anything</returns>
        private CellSelectionResult GetSelection(int minimumColumns, int maximumColumns, string selectionMessage, string cancelButtonLabel, bool allowUserToPivot, bool selectionWasDefaulted, bool shownColumnsOnly)
        {
            // Handle default selections: we may need to come in with a pre-selected area and force the user to confirm it.  However, if the user gives an illegal selection, we need to give errors.  So we keep a state of whether the selection presently on the grid is the default or is user-selected.
            bool selectionIsDefault = selectionWasDefaulted;
            const string msgTi = "StatsDirect Data Selection";

            // Get the number of selections & Last Row, Col info
            CellSelection sel = new();
            while (true)
            {
                // Get total number of columns and indexes to them
                IGrid grid = this;
                Range selection = grid.Selection;
                Area usedArea = grid.UsedArea;
                int hidden = 0;
                // The cell where the cursor stood when ranges were added to it with Ctrl is not one of the columns (Range.DataAreas)
                foreach (Area from in selection.DataAreas)
                {
                    Area usedFrom = from.Intersect(usedArea);
                    if (usedFrom.Cells > 0)
                    {
                        int rows = usedFrom.Rows;

                        if (rows > sel.LongestRowCount)
                            sel.LongestRowCount = rows;
                        int cols = usedFrom.Columns;
                        if (cols >= 0)
                        {
                            // For each selected column, record the column index and how many rows it has
                            for (int c = usedFrom.Left; c <= usedFrom.Right; c++)
                            {
                                if (shownColumnsOnly && IsHiddenColumn(c))
                                {
                                    hidden++;
                                    continue;
                                }
                                CellColumnSelection ccs = new(this) { WorkbookPath = grid.WorkbookPath, WorksheetName = grid.ActiveWorksheetName, ColumnIndex = c, RowIndex = usedFrom.Top, RowCount = rows };
                                sel.ColumnSelections.Add(ccs);
                            }
                        }
                    }
                }

                // Check the selection
                bool hasSelection = grid.HasSelection();
                if (sel.TotalColumns >= minimumColumns && sel.TotalColumns <= maximumColumns && hasSelection && !selectionIsDefault)
                {
                    // Fits our criteria; return it
                    return new CellSelectionResult { CellSelection = sel, UserCancelled = false, WasPivoted = false };
                }
                // There's a problem, and this selection is inappropriate.  Or, this is the first time we've come in with a default selection, so the user has to confirm it.

                // Create an intelligent message to the user and show it
                if (hasSelection && sel.TotalColumns + hidden > 0 && !selectionIsDefault)
                    GridSelectionProcessor.SelNumWarn(minimumColumns, maximumColumns, sel.TotalColumns, msgTi, hidden);
                string fullSelectionMessage = selectionMessage;
                if (minimumColumns == maximumColumns)
                    fullSelectionMessage += " (" + minimumColumns.ToString() + " column" + (minimumColumns > 1 ? "s" : string.Empty) + ")";
                else
                    fullSelectionMessage += " (Min " + minimumColumns.ToString() + ": Max " + maximumColumns.ToString() + ")";
                // With a report or another window in front, the cells asked for could not be seen.
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                EnsureActive();
                // Between two questions the worksheet keeps the colour that marks it.
                Color oldBackColor = BackColor;
                bool marks = oldBackColor != SystemColors.Info;
                if (marks) BackColor = SystemColors.Info;
                // The step ends with the worksheet that it asks in, as with Cancel.
                static void EndWithWindow(object sender, FormClosedEventArgs e) => SdApplication.SoleInstance.NoteEndOfSelection(false);
                FormClosed += EndWithWindow;
                try
                {
                    if (!SdApplication.SoleInstance.SelectCells(fullSelectionMessage, cancelButtonLabel, maximumColumns > 1, allowUserToPivot, out bool wasPivoted))
                    {
                        // The user either cancelled or pivoted
                        return new CellSelectionResult { UserCancelled = !wasPivoted, WasPivoted = wasPivoted };
                    }
                }
                finally
                {
                    FormClosed -= EndWithWindow;
                    if (marks) SdApplication.SoleInstance.WhenSelectionBarGoes(() => { if (!IsDisposed) BackColor = oldBackColor; });
                }
                if (SdApplication.SoleInstance.ActiveMdiChild is frmSpreadsheetGear other && other != this && ((IGrid)other).HasSelection())
                    return new CellSelectionResult { Elsewhere = other };

                // Clear this inappropriate selection (and go round the loop again)
                sel.Clear();
                selectionIsDefault = false;
            }
        }

        /// <summary>
        /// Returns a DataFrame containing the selected data, or null if there was an error or selection was cancelled.
        /// </summary>
        /// <param name="rowLengthHint"> </param>
        /// <param name="mode">The way in which the acquired data will be placed into the data structure</param>
        /// <param name="minimumColumns">The minimum acceptable number of columns</param>
        /// <param name="maximumColumns">The maximum acceptable number of columns</param>
        /// <param name="selectionMessage">The prompt for the user</param>
        /// <param name="cancelButtonLabel">If non-null, the cancel button will take this label</param>
        /// <param name="allowUserToPivot">If true, the user is asked about grouping by identifier</param>
        /// <param name="mightBeBatching">If true, we might be selecting data in a batch.  If batching, GetCellEqual should remember where its data came from and should re-select if such memory is present.  If not batching, GetCellEqual should clear memory and not pre-select.</param>
        /// <param name="userCancelled">If true, the user cancelled the selection</param>
        /// <param name="wasPivoted">If true, the user changed from selecting groups by column to by identifier, or vice versa</param>
        /// <param name="originGroup"></param>
        /// <returns></returns>
        public DataFrame GetCellArray(int rowLengthHint, DataAcquisitionMode mode, int minimumColumns, int maximumColumns, string selectionMessage, string cancelButtonLabel, bool allowUserToPivot, bool mightBeBatching, out bool userCancelled, out bool wasPivoted, int originGroup, WorksheetOrigin rowReference = null, IReadOnlyList<bool> codingRows = null)
        {
            bool shouldDefaultSelection = null != mostRecentCellSelectionDuringBatch && mightBeBatching;
            if (shouldDefaultSelection)
            {
                // Set up the cell selection from its memory.
                IGrid grid = this;
                CellColumnSelection col = mostRecentCellSelectionDuringBatch.ColumnSelections[0];
                grid.Selection = new Range(new[] { new Area(grid, col.RowIndex, col.ColumnIndex, col.RowIndex + col.RowCount - 1, col.ColumnIndex) });
            }

            // An analysis leaves out what is hidden: a hidden column between two that were selected in one drag is not a third. Commands that sort,
            // export or change a block of cells (several columns in these modes) take the whole of it.
            bool wholeBlock = maximumColumns > 1 && mode is DataAcquisitionMode.Text or DataAcquisitionMode.TextNoTitles or DataAcquisitionMode.TextWithFormulae or DataAcquisitionMode.Variant;
            CellSelectionResult cellSelectionResult = GetSelection(minimumColumns, maximumColumns, selectionMessage, cancelButtonLabel, allowUserToPivot, shouldDefaultSelection, !wholeBlock);
            selectedIn = cellSelectionResult.Elsewhere;
            if (selectedIn != null)
            {
                cellSelectionResult.Elsewhere.mostRecentCellSelectionDuringBatch = null;   // what is selected there now is meant, not that window's own last run
                DataFrame there = selectedIn.GetCellArray(rowLengthHint, mode, minimumColumns, maximumColumns, selectionMessage, cancelButtonLabel, allowUserToPivot, mightBeBatching,
                    out userCancelled, out wasPivoted, originGroup, rowReference, codingRows);
                selectedIn = selectedIn.SelectedIn;
                return there;
            }
            userCancelled = cellSelectionResult.UserCancelled;
            // Titles and values the selection read before this calculation are read again (A2, A3)
            if (!userCancelled && CalculateIfManual())
                foreach (CellColumnSelection column in cellSelectionResult.CellSelection?.ColumnSelections ?? [])
                    column.Recalculated();
            wasPivoted = cellSelectionResult.WasPivoted;
            CellSelection cellSelection = cellSelectionResult.CellSelection;

            if (mightBeBatching)
                mostRecentCellSelectionDuringBatch = cellSelection;

            if (null == cellSelection)
            {
                // No selection
                return null;
            }

            try
            {
                DataFrame frame = CellArrayProcessor.ProcessCellArrayWithReference(cellSelection, mode, rowLengthHint, false, false, originGroup, ((WindowInformation)Tag).FriendlyName, rowReference, codingRows);
                // Columns with no data are left out: those that remain must still be enough
                int withData = cellSelection.TotalColumns - (frame?.ColumnsLeftOut ?? 0);
                if (frame?.ColumnsLeftOut > 0 && withData < minimumColumns)
                {
                    SdApplication.SoleInstance.MsgboxX(Formatting.ERRCOLON + "you must select " + minimumColumns + " columns" + (minimumColumns == maximumColumns ? "" : " or more") + " that have data, but "
                        + (withData == 1 ? "only one" : "only " + withData) + " of the " + cellSelection.TotalColumns + " that you selected has data.",
                        MessageBoxButtons.OK, MessageBoxIcon.Exclamation, "Worksheet Data Selection", true);
                    return null;
                }
                return frame;
            }
            catch (WorksheetNumberFormatException ex)
            {
                throw new TemplateOperationCancelledException(ex.Message, "Worksheet Data Selection");
            }
        }

        /// <summary>
        /// The guts of the data conversion to a double.
        /// This will be inlined in optimised code.
        /// </summary>
        /// <param name="val">The value to be converted</param>
        /// <returns>MISSING if the value could not be converted, MISSING * 10 if the value was previously MISSING, or the converted value</returns>
        public static double ToCellValue(object val) => WorksheetNumber.Parse(val, out _);

        /// <summary>
        /// The guts of the data conversion to a DateTime.
        /// This will be inlined in optimised code.
        /// </summary>
        /// <param name="val">The value to be converted</param>
        /// <returns>DateTime.MinValue if the value could not be converted, or the converted value</returns>
        public static DateTime ToCellDateValue(object val)
        {
            if (null == val)
                return DateTime.MinValue;
            if (val is DateTime)
                return (DateTime)val;
            if (val is double)
                return DayOf((double)val);
            if (val is int)
                return DayOf((int)val);
            if (val is string)
                return Parsing.Cdate_Txt((string)val);
            return DateTime.MinValue;
        }

        /// <summary>
        /// The day and time of a number in the worksheet, DateTime.MinValue where it is none. As Excel does, the worksheet counts a 29 February
        /// 1900 that never was, so its days before that are one behind those of DateTime.FromOADate.
        /// </summary>
        private static DateTime DayOf(double number) =>
            number is >= 0 and < 2958466 ? DateTime.FromOADate(number is >= 1 and < 60 ? number + 1 : number) : DateTime.MinValue;

        /// <summary>
        /// Get the single cell value at the specified row and column.
        /// </summary>
        /// <param name="row"></param>
        /// <param name="column"></param>
        /// <returns>MISSING if the value could not be converted, MISSING * 10 if the value was previously MISSING, or the converted value</returns>
        double IGetCells.GetCellValue(int row, int column)
        {
            return workbookView.WithLock(() => ToCellValue(workbookView.ActiveWorksheet.Cells[row, column].Value));
        }

        bool IGetCells.CanBeColumnTitle(int row, int column) => workbookView.WithLock(() =>
        {
            object value = workbookView.ActiveWorksheet.Cells[row, column].Value;
            return WorksheetNumber.Parse(value, out var issue) == Constant.MISSING
                && issue is not (WorksheetNumberIssue.InvalidGrouping or WorksheetNumberIssue.OutOfRange);
        });

        string IGetCells.GetCellText(int row, int column)
        {
            return workbookView.WithLock(() =>
            {
                object val = workbookView.ActiveWorksheet.Cells[row, column].Value;
                return null == val ? string.Empty : val.ToString();
            });
        }

        /// <summary>
        /// Brings formula results up to date before StatsDirect reads them for an analysis, R data or an assistant: a workbook that
        /// calculates manually can hold results older than the cells they come from, or none, so it is calculated first, as F9 does. It
        /// keeps calculating manually.
        /// </summary>
        internal bool CalculateIfManual() => workbookView.WithLock(() =>
        {
            IWorkbookSet set = workbookView.ActiveWorkbookSet;
            if (set.Calculation == SpreadsheetGear.Calculation.Automatic) return false;
            set.Calculate();
            return true;
        });

        /// <summary>
        /// The cells of the active sheet in this column and these rows, with that sheet itself: an operation checks them before it works
        /// out and writes its results, and offers the sheet as the first place for them, whichever sheet is in front by then.
        /// </summary>
        public SourceCells Source(int column, int firstRow, int lastRow)
        {
            if (lastRow < firstRow)
                return null;
            WeakReference<frmSpreadsheetGear> window = new(this);
            return workbookView.WithLock(() =>
            {
                IWorksheet sheet = workbookView.ActiveWorksheet;
                WeakReference<IWorksheet> held = new(sheet);
                IRange cells = sheet.Cells[firstRow, column, lastRow, column];
                return new SourceCells(sheet.Name + "!" + cells.Address.Replace("$", ""), Stamp(cells),
                    () => window.TryGetTarget(out frmSpreadsheetGear grid) && held.TryGetTarget(out IWorksheet same) ? grid.StampOf(same, column, firstRow, lastRow) : null,
                    () => window.TryGetTarget(out frmSpreadsheetGear grid) && held.TryGetTarget(out IWorksheet same) ? grid.PaneOf(same) : null);
            });
        }

        // The same cells of the same sheet now; null when the sheet has been deleted or its window closed
        private byte[] StampOf(IWorksheet sheet, int column, int firstRow, int lastRow)
        {
            if (IsDisposed)
                return null;
            return workbookView.WithLock(() =>
            {
                if (!Holds(sheet))
                    return null;
                IWorkbookSet set = workbookView.ActiveWorkbookSet;
                if (set.Calculation != SpreadsheetGear.Calculation.Automatic)
                    set.Calculate();
                return Stamp(sheet.Cells[firstRow, column, lastRow, column]);
            });
        }

        // That sheet as the destinations list names it now; null when it has gone
        private Pane PaneOf(IWorksheet sheet)
        {
            if (IsDisposed)
                return null;
            WindowInformation info = WindowInformation;
            string prefix = Text;
            return workbookView.WithLock(() => Holds(sheet) ? new Pane(prefix + " " + sheet.Name, info, sheet.Name) : null);
        }

        private bool Holds(IWorksheet sheet)
        {
            foreach (IWorksheet each in workbookView.ActiveWorkbook.Worksheets)
                if (ReferenceEquals(each, sheet))
                    return true;
            return false;
        }

        // A digest of the values in these cells, each with its kind, in order
        private static byte[] Stamp(IRange cells)
        {
            object value = cells.Value;
            object[,] values = value as object[,] ?? new object[,] { { value } };
            using System.Security.Cryptography.IncrementalHash hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            Span<byte> item = stackalloc byte[9];
            foreach (object cell in values)
            {
                string text;
                switch (cell)
                {
                    case null:
                        item[0] = 0; hash.AppendData(item[..1]); continue;
                    case double number:
                        item[0] = 1; System.Buffers.Binary.BinaryPrimitives.WriteInt64LittleEndian(item[1..], BitConverter.DoubleToInt64Bits(number)); hash.AppendData(item); continue;
                    case bool truth:
                        item[0] = truth ? (byte)2 : (byte)3; hash.AppendData(item[..1]); continue;
                    case string words:
                        item[0] = 4; text = words; break;
                    default:
                        item[0] = 5; text = cell.GetType().Name + ":" + Convert.ToString(cell, CultureInfo.InvariantCulture); break;
                }
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(item[1..5], text.Length);
                hash.AppendData(item[..5]);
                hash.AppendData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(text.AsSpan()));
            }
            return hash.GetHashAndReset();
        }
        /// <summary>
        /// Obtain a raw array of objects from SpreadsheetGear, ensuring that even a single cell is wrapped in a 2-D array for subsequent processing.
        /// </summary>
        /// <param name="column">The grid column (indexed from 0) from which to obtain the values</param>
        /// <param name="firstRow">The first grid row (indexed from 0) to include in the results</param>
        /// <param name="lastRow">The last grid row (indexed from 0) to include in the results</param>
        /// <returns></returns>
        public (object[,], int) GetCellObjects(int column, int firstRow, int lastRow)
        {
            if (lastRow < firstRow)
                return (new object[0, 0], 0);

            return workbookView.WithLock(() =>
            {
                object val = workbookView.ActiveWorksheet.Cells[firstRow, column, lastRow, column].Value;
                if (null != val && val.GetType().IsArray)
                {
                    // If we get here, the returned value is an array.  Some of the rows may be hidden; if so, we should return only the visible data.
                    object[,] valArray = (object[,])val;
                    int validRows = 0;
                    for (int rowOffset = 0; rowOffset <= lastRow - firstRow; rowOffset++)
                    {
                        bool hidden = workbookView.ActiveWorksheet.Cells[firstRow + rowOffset, column].EntireRow.Hidden;
                        if (!hidden)
                        {
                            if (validRows != rowOffset)
                            {
                                // We can guarantee there is only one column, so the array minor index must always be 0
                                valArray[validRows, 0] = valArray[rowOffset, 0];
                            }
                            validRows++;
                        }
                    }
                    return (valArray, validRows);
                }

                // If we get here, the returned value is a single cell.  It may still be hidden.
                return (
                    new[,] { { val } },
                    workbookView.ActiveWorksheet.Cells[firstRow, column].EntireRow.Hidden ? 0 : 1
                );
            });
        }

        /// <summary>
        /// Obtain a raw array of formulae from SpreadsheetGear, ensuring that even a single cell is wrapped in a 2-D array for subsequent processing.
        /// </summary>
        /// <param name="column">The grid column (indexed from 0) from which to obtain the values</param>
        /// <param name="firstRow">The first grid row (indexed from 0) to include in the results</param>
        /// <param name="lastRow">The last grid row (indexed from 0) to include in the results</param>
        /// <returns></returns>
        (string[], int) IGetCells.GetCellFormulae(int column, int firstRow, int lastRow)
        {
            return workbookView.WithLock(() =>
            {
                string[] result = new string[lastRow - firstRow + 1];
                int validRows = 0;
                for (int row = firstRow; row <= lastRow; row++)
                {
                    bool hidden = workbookView.ActiveWorksheet.Cells[row, column].EntireRow.Hidden;
                    if (!hidden)
                        result[validRows++] = workbookView.ActiveWorksheet.Cells[row, column].Formula;
                }
                return (result, validRows);
            });
        }

        int[] IGetCells.GetVisibleRowIndices(int column, int firstRow, int lastRow)
        {
            if (lastRow < firstRow)
                return Array.Empty<int>();
            return workbookView.WithLock(() =>
            {
                List<int> rows = new();
                for (int row = firstRow; row <= lastRow; row++)
                    if (!workbookView.ActiveWorksheet.Cells[row, column].EntireRow.Hidden)
                        rows.Add(row);
                return rows.ToArray();
            });
        }

        (double[], int) IGetCells.GetCellValues(int column, int firstRow, int lastRow)
        {
            var read = ((IGetCells)this).ReadNumericCells(column, firstRow, lastRow);
            read.RequireValidNumbers(column);
            return (read.Values, read.VisibleRows);
        }

        WorksheetNumericValues IGetCells.ReadNumericCells(int column, int firstRow, int lastRow) => workbookView.WithLock(() =>
        {
            if (IsHiddenColumn(column))
                return new WorksheetNumericValues(null, 0);

            (object[,] values, int nonHiddenRowCount) = GetCellObjects(column, firstRow, lastRow);
            double[] returnValues = new double[nonHiddenRowCount];
            Dictionary<int, (int PhysicalRow, WorksheetNumberIssue Issue)> misplaced = null;
            Dictionary<int, bool> cancellations = null;
            Dictionary<int, double> decimalCalculations = null;
            int[] visibleRows = null;
            var cells = workbookView.ActiveWorksheet.Cells;
            // HasFormula describes only the first cell. HasFormulaDefined
            // distinguishes a mixed range from a column entirely of readings.
            var range = nonHiddenRowCount > 0 ? cells[firstRow, column, lastRow, column] : null;
            bool formulas = range != null && (range.HasFormula || !range.HasFormulaDefined);
            int PhysicalRow(int row) => nonHiddenRowCount == lastRow - firstRow + 1 ? firstRow + row :
                (visibleRows ??= ((IGetCells)this).GetVisibleRowIndices(column, firstRow, lastRow))[row];
            for (int r = 0; r < nonHiddenRowCount; r++)
            {
                returnValues[r] = WorksheetNumber.Parse(values[r, 0], out var issue);
                if (formulas && values[r, 0] is double value)
                {
                    var evidence = WorksheetNumber.Calculation(cells[PhysicalRow(r), column], value);
                    if (evidence.Cancellation is bool difference)
                        (cancellations ??= new()).Add(r, difference);
                    if (evidence.DecimalTarget is double target)
                        (decimalCalculations ??= new()).Add(r, target);
                }
                if (issue != WorksheetNumberIssue.None)
                {
                    // Compacted values have no gaps for hidden rows. Record the physical cell.
                    (misplaced ??= new()).Add(r, (PhysicalRow(r), issue));
                }
            }
            return new WorksheetNumericValues(returnValues, nonHiddenRowCount, misplaced, cancellations, decimalCalculations);
        });

        private bool IsHiddenColumn(int column)
        {
            return workbookView.WithLock(() => workbookView.ActiveWorksheet.Cells[0, column].EntireColumn.Hidden);
        }

        (DateTime[], int) IGetCells.GetCellDateValues(int column, int firstRow, int lastRow)
        {
            (object[,] values, int nonHiddenRowCount) = GetCellObjects(column, firstRow, lastRow);

            // In a workbook that counts its days from 1904 each day is a number 1462 lower. A time without a date is the same in both.
            bool from1904 = workbookView.WithLock(() => workbookView.ActiveWorkbook.Date1904);
            DateTime[] returnValues = new DateTime[nonHiddenRowCount];
            for (int r = 0; r < nonHiddenRowCount; r++)
                returnValues[r] = ToCellDateValue(from1904 && values[r, 0] is double day && day >= 1 ? day + 1462 : values[r, 0]);
            return (returnValues, nonHiddenRowCount);
        }

        /// <summary>
        /// Obtain a raw array of display strings from SpreadsheetGear, ensuring that even a single cell is wrapped in a 2-D array for subsequent processing.
        /// </summary>
        /// <param name="column">The grid column (indexed from 0) from which to obtain the values</param>
        /// <param name="firstRow">The first grid row (indexed from 0) to include in the results</param>
        /// <param name="lastRow">The last grid row (indexed from 0) to include in the results</param>
        /// <returns>(dispplay strings, hidden row count)</returns>
        (string[], int) IGetCells.GetCellTexts(int column, int firstRow, int lastRow)
        {
            return workbookView.WithLock(() =>
            {
                string[] returnedValues = new string[lastRow - firstRow + 1];
                int validRows = 0;
                for (int i = 0; i <= lastRow - firstRow; i++)
                {
                    bool hidden = workbookView.ActiveWorksheet.Cells[firstRow + i, column].EntireRow.Hidden;
                    if (!hidden)
                        returnedValues[validRows++] = workbookView.ActiveWorksheet.Cells[firstRow + i, column].Text;
                }
                return (returnedValues, validRows);
            });
        }

        /// <summary>
        /// Fake a column name for this column: A for 0, B for 1, AA for 26, BA for 52 etc.
        /// </summary>
        /// <param name="col"></param>
        /// <returns></returns>
        string IGetCells.GetColumnTitle(int col)
        {
            const int A = 65;
            int prefixValue = col / 26 - 1;
            int suffixValue = col % 26;
            if (prefixValue < 0)
                return new string(new[] { (char)(suffixValue + A) });
            return new string(new[] { (char)(prefixValue + A), (char)(suffixValue + A) });
        }

        private void workbookView_KeyDown(object sender, KeyEventArgs e)
        {
            if (SdApplication.SoleInstance.IsSelecting && e.KeyCode == Keys.Enter)
            {
                // This changes the state both for selecting and for data input, but is OK because we only get here if we're selecting.
                SdApplication.SoleInstance.NoteEndOfSelection(true);
                e.Handled = true;
            }
        }

        public override IList<Pane> AvailablePanes
        {
            get
            {
                WindowInformation info = WindowInformation;
                string prefix = Text;
                List<Pane> panes = new();
                workbookView.WithLock(() =>
                {
                    foreach (IWorksheet sheet in workbookView.ActiveWorkbook.Worksheets)
                        panes.Add(new Pane(prefix + " " + sheet.Name, info, sheet.Name));
                });
                panes.Add(new Pane("New sheet in " + prefix, info, null));
                return panes;
            }
        }

        /// <summary>
        /// At present, this checks for bold, underline, or quotes.
        /// </summary>
        /// <param name="columnIndex"></param>
        /// <param name="rowIndex"></param>
        /// <returns></returns>
        bool IGetCells.IsFormattedLikeATitle(int columnIndex, int rowIndex)
        {
            // TODO: Cross-workbook cell selections
            return workbookView.WithLock(() =>
            {
                IWorksheet worksheet = workbookView.ActiveWorksheet;
                IRange cell = worksheet.Range[rowIndex, columnIndex];
                if (cell.Font.Bold || cell.Font.Underline != UnderlineStyle.None)
                    return true;
                object oV = cell.Value;
                if (null == oV)
                    return false;
                string v = oV.ToString();
                return v.StartsWith("\"") || v.StartsWith("'");
            });
        }

        public override bool SelectPane(Pane pane)
        {
            bool succeeded = true;
            workbookView.ActiveWorkbookSet.WithLock(() =>
            {
                if (null == pane || null == pane.Tag)
                {
                    // New pane
                    IWorksheet worksheet = workbookView.ActiveWorkbook.Worksheets.Add();
                    workbookView.ActiveSheet = worksheet;
                }
                else
                {
                    // Existing pane, selected by name.  If the name doesn't exist any more, return false.
                    string sheetName = (string)pane.Tag;
                    IWorksheet worksheet = workbookView.ActiveWorkbook.Worksheets[sheetName];
                    succeeded = null != worksheet;
                    workbookView.ActiveSheet = worksheet;
                }
            });
            return succeeded;
        }

        public override Pane SelectedPane
        {
            get
            {
                WindowInformation info = WindowInformation;
                string prefix = Text;
                return workbookView.ActiveWorkbookSet.WithLock(() =>
                {
                    IWorksheet sheet = workbookView.ActiveWorksheet;
                    return new Pane(prefix + " " + sheet.Name, info, sheet.Name);
                });
            }
        }

        private void cutToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MdiParent is frmMain main && main.TryCalculatorEdit("cut")) return;
            DoOrWarn(workbookView.Cut, "Cut failed");
        }

        private void copyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MdiParent is frmMain main && main.TryCalculatorEdit("copy")) return;
            DoOrWarn(workbookView.Copy, "Copy failed");
        }

        private void pasteToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MdiParent is frmMain main && main.TryCalculatorEdit("paste")) return;
            DoOrWarn(workbookView.Paste, "Paste failed");
        }

        private void pasteSpecialToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(PasteSpecial, "Paste Special failed");
        }

        private void PasteSpecial()
        {
            using frmPasteSpecial frm = new();
            frm.ShowDialog(this);
            if (!frm.UserCancelled)
                workbookView.PasteSpecial(frm.PasteType, PasteOperation.None, false, false);
        }

        private void printToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(Print, "Print failed");
        }

        private void printPreviewToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(workbookView.PrintPreview, "Print preview failed");
        }

        private void pageSetupToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(PageSetup, "Page setup failed");
        }

        private void PageSetup()
        {
            if (null != workbookView && null != workbookView.ActiveWorksheet)
            {
                IPageSetup pageSetup = workbookView.ActiveWorksheet.PageSetup;

                // Show the dialog
                using PageSetupDialog pageSetupDialog = new();
                workbookView.WithLock(() =>
                {
                    // Pull settings into the page setup dialog
                    pageSetupDialog.PageSettings = new System.Drawing.Printing.PageSettings { Color = !pageSetup.BlackAndWhite, Landscape = pageSetup.Orientation == PageOrientation.Landscape, Margins = { Top = PointsToHundredths(pageSetup.TopMargin), Bottom = PointsToHundredths(pageSetup.BottomMargin), Left = PointsToHundredths(pageSetup.LeftMargin), Right = PointsToHundredths(pageSetup.RightMargin) } };
                    // pageSetupDialog.PageSettings.PaperSize = pageSetup.PaperSize;
                });

                pageSetupDialog.AllowOrientation = true;
                pageSetupDialog.AllowMargins = true;
                // pageSetupDialog.AllowPaper = true;
                DialogResult res = pageSetupDialog.ShowDialog(SdApplication.SoleInstance.DialogOwner);
                if (res == DialogResult.OK)
                {
                    // Save settings into SSG's sheet settings
                    workbookView.WithLock(() =>
                    {
                        pageSetup.BlackAndWhite = !pageSetupDialog.PageSettings.Color;
                        pageSetup.Orientation = pageSetupDialog.PageSettings.Landscape ? PageOrientation.Landscape : PageOrientation.Portrait;
                        pageSetup.TopMargin = HundredthsToPoints(pageSetupDialog.PageSettings.Margins.Top);
                        pageSetup.BottomMargin = HundredthsToPoints(pageSetupDialog.PageSettings.Margins.Bottom);
                        pageSetup.LeftMargin = HundredthsToPoints(pageSetupDialog.PageSettings.Margins.Left);
                        pageSetup.RightMargin = HundredthsToPoints(pageSetupDialog.PageSettings.Margins.Right);
                        // pageSetupDialog.PageSettings.PaperSize = pageSetup.PaperSize;
                    });
                }
            }
        }

        private static double HundredthsToPoints(int hundredths)
        {
            return hundredths / 100.0 * 72.0;
        }

        private static int PointsToHundredths(double points)
        {
            return (int)(points / 72.0 * 100.0);
        }

        private void undoToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MdiParent is frmMain main && main.TryCalculatorEdit("undo")) return;
            DoOrWarn(EditUndo, "Undo failed");
        }

        internal override bool CanUndo => workbookView.WithLock(() => workbookView.ActiveCommandManager.CanUndo);
        internal override bool CanRedo => workbookView.WithLock(() => workbookView.ActiveCommandManager.CanRedo);

        internal override void EditUndo()
        {
            if (workbookView.ActiveCommandManager.CanUndo)
                workbookView.ActiveCommandManager.Undo();
        }

        private void cellsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ShowRangeExplorer, "Format cells failed");
        }

        private void sheetToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(InsertSheet, "Insert sheet failed");
        }

        private void InsertSheet()
        {
            workbookView.WithLock(() => workbookView.ActiveWorksheet = workbookView.ActiveWorkbook.Worksheets.AddBefore(workbookView.ActiveWorksheet));
        }

        private void rowToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(InsertRow, "Insert row failed");
        }

        private void InsertRow()
        {
            workbookView.WithLock(() =>
            {
                IRange currentRange = workbookView.RangeSelection;
                if (currentRange.IsEntireColumns)
                {
                    SdApplication.SoleInstance.MsgboxX("You cannot insert an entire worksheet's height of blank rows.  Please select fewer rows.", MessageBoxButtons.OK, MessageBoxIcon.Error, "Insert rows", false);
                    return;
                }

                ExecuteInsert(workbookView, currentRange.EntireRow);
            });
        }

        private void columnToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(InsertColumn, "Insert column failed");
        }

        private void InsertColumn()
        {
            workbookView.WithLock(() =>
            {
                IRange currentRange = workbookView.RangeSelection;
                if (currentRange.IsEntireRows)
                {
                    SdApplication.SoleInstance.MsgboxX("You cannot insert an entire worksheet's width of blank columns.  Please select fewer columns.", MessageBoxButtons.OK, MessageBoxIcon.Error, "Insert columns", false);
                    return;
                }

                ExecuteInsert(workbookView, currentRange.EntireColumn);
            });
        }

        private void cellsToolStripMenuItem1_Click(object sender, EventArgs e)
        {
            DoOrWarn(InsertCells, "Insert cells failed");
        }

        private void InsertCells()
        {
            using frmInsertCells frm = new();
            frm.ShowDialog(this);
            if (!frm.UserCancelled)
            {
                workbookView.WithLock(() =>
                {
                    if (frm.IsEntire)
                    {
                        if (InsertShiftDirection.Right == frm.InsertShiftDirection)
                            ExecuteInsert(workbookView, workbookView.RangeSelection.EntireColumn);
                        else
                            ExecuteInsert(workbookView, workbookView.RangeSelection.EntireRow);
                    }
                    else
                    {
                        ExecuteInsert(workbookView, workbookView.RangeSelection, frm.InsertShiftDirection);
                    }
                });
            }
        }

        private void sheetSettingsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(SheetSettings, "Sheet settings failed");
        }

        private void SheetSettings()
        {
            workbookView.WithLock(() =>
            {
                IWorkbookSet workbookSet = workbookView.ActiveWorkbookSet;
                WorkbookExplorer explorer = new(workbookSet) { Text = "Sheet settings" };
                explorer.Show(workbookView);
            });
        }

        private void findToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ShowFindDialog, "Find failed");
        }

        private void ShowFindDialog()   // the Find dialog, from the Edit menu; Find on the toolbar opens Find and Replace
        {
            // Fix this rather nasty workaround once SpreadsheetGear has API support for its find dialog
            workbookView.Focus();
            SendKeys.Send("^f");
            Application.DoEvents(); // Force processing of events, in this case showing the find dialog
        }

        private void replaceToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(EditReplace, "Replace failed");
        }

        internal override void EditFind() => DoOrWarn(EditReplace, "Find and Replace failed");   // Find on the toolbar: the Find and Replace dialog

        private void EditReplace()
        {
            // Fix this rather nasty workaround once SpreadsheetGear has API support for its replace dialog
            workbookView.Focus();
            SendKeys.Send("^h");
            Application.DoEvents(); // Force processing of events, in this case showing the replace dialog
        }

        /// <summary>
        /// Send keystrokes to this grid as if the user had typed them, bringing the grid to the front first.
        /// </summary>
        /// <param name="keys">The keystrokes, in System.Windows.Forms.SendKeys format</param>
        internal void SendKeysToGrid(string keys)
        {
            EnsureActive();
            workbookView.Focus();
            SendKeys.Send(keys);
            Application.DoEvents(); // Force processing of events, so the keystrokes take effect before we return
        }

        private void goToCellToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(GoToCell, "Go to cell failed");
        }

        private void GoToCell()
        {
            string cell = SdApplication.SoleInstance.GetString("Enter the cell address, for example G54", "Go to cell", string.Empty);
            workbookView.WithLock(() =>
            {
                if (null != cell)
                    workbookView.ActiveWorksheet.Cells[cell].Activate();
            });
        }

        private void clearSelectionToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ClearSelectedCells, "Clear selection failed");
        }

        private void ClearSelectedCells()
        {
            workbookView.Focus();
            SendKeys.Send("{DEL}");
            Application.DoEvents(); // Force processing of events, in this case clearing the selection
        }

        private void deleteSpecialToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(DeleteSpecial, "Delete Special failed");
        }

        private void DeleteSpecial()
        {
            using frmDeleteSpecial frm = new();
            frm.ShowDialog(this);
            if (!frm.UserCancelled)
            {
                workbookView.WithLock(() =>
                {
                    if (frm.IsEntire)
                    {
                        if (DeleteShiftDirection.Left == frm.DeleteShiftDirection)
                            ExecuteDelete(workbookView, workbookView.RangeSelection.EntireColumn);
                        else
                            ExecuteDelete(workbookView, workbookView.RangeSelection.EntireRow);
                    }
                    else
                    {
                        ExecuteDelete(workbookView, workbookView.RangeSelection, frm.DeleteShiftDirection);
                    }
                });
            }

        }

        private void deleteColumnToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(DeleteColumn, "Delete column failed");
        }

        private void DeleteColumn()
        {
            workbookView.WithLock(() =>
            {
                ExecuteDelete(workbookView, workbookView.RangeSelection.EntireColumn);
            });
        }

        private void deleteRowToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(DeleteRow, "Delete row failed");
        }

        private void DeleteRow()
        {
            workbookView.WithLock(() =>
            {
                ExecuteDelete(workbookView, workbookView.RangeSelection.EntireRow);
            });
        }

        private void deleteSheetToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(DeleteSheet, "Delete sheet failed");
        }

        private void DeleteSheet()
        {
            if (workbookView.WithLock(() => workbookView.ActiveWorkbook.Worksheets.Cast<IWorksheet>().Count(sheet => sheet.Visible == SheetVisibility.Visible)) < 2)
            {
                SdApplication.SoleInstance.MsgboxX("This is the only sheet that shows in the workbook, so it cannot be deleted. Add or unhide another sheet first.",
                    MessageBoxButtons.OK, MessageBoxIcon.Information, "Delete Sheet", false);
                return;
            }
            bool shouldDelete = SdApplication.SoleInstance.Query("This will delete the current sheet. You cannot undo this operation. Are you sure you want to delete this sheet?", "Delete sheet");
            if (shouldDelete)
                workbookView.WithLock(() => workbookView.ActiveWorksheet.Delete());
        }

        private void describeColumnDataToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(DescribeColumn, "Description failed");
        }

        private void DescribeColumn()
        {
            try
            {
                // This describes the column.  If there's not a column selection... select it!
                if (workbookView.RangeSelection.CellCount < 2)
                {
                    workbookView.WithLock(() =>
                    {
                        IRange cellSelection = workbookView.RangeSelection;
                        cellSelection.EntireColumn.Select();
                    });
                }
                DoOperation("QuickSummary");
            }
            catch (CancelCurrentOperationAndDoException)
            {
                // Give up!
            }
        }

        private void fillDownToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(EditFillDown, "Fill down failed");
        }

        private void EditFillDown()
        {
            workbookView.WithLock(() => workbookView.ActiveCommandManager.Execute(new UndoWrapper(workbookView.RangeSelection, "Fill down", () => { workbookView.RangeSelection.FillDown(); return true; })));
        }

        private void fillRightToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(EditFillRight, "Fill right failed");
        }

        private void EditFillRight()
        {
            workbookView.WithLock(() => workbookView.ActiveCommandManager.Execute(new UndoWrapper(workbookView.RangeSelection, "Fill right", () => { workbookView.RangeSelection.FillRight(); return true; })));
        }

        private void rowHideToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(HideRow, "Hide row failed");
        }

        private void HideRow()
        {
            workbookView.WithLock(() =>
            {
                IRange currentRange = workbookView.RangeSelection.EntireRow;
                currentRange.Hidden = true;
            });
        }

        private void rowUnhideToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(UnhideRow, "Unhide row failed");
        }

        private void UnhideRow()
        {
            workbookView.WithLock(() =>
            {
                IRange currentRange = workbookView.RangeSelection.EntireRow;
                currentRange.Hidden = false;
            });
        }

        private void columnHideToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(HideColumn, "Hide column failed");
        }

        private void HideColumn()
        {
            workbookView.WithLock(() =>
            {
                IRange currentRange = workbookView.RangeSelection.EntireColumn;
                currentRange.Hidden = true;
            });
        }

        private void columnUnhideToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(UnhideColumn, "Unhide column failed");
        }

        private void UnhideColumn()
        {
            workbookView.WithLock(() =>
            {
                IRange currentRange = workbookView.RangeSelection.EntireColumn;
                currentRange.Hidden = false;
            });
        }

        private void freezePanesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(FreezePanes, "Freeze panes failed");
        }

        private void FreezePanes()
        {
            workbookView.WithLock(() =>
            {
                IWorksheet worksheet = workbookView.ActiveWorksheet;
                IWorksheetWindowInfo info = worksheet.WindowInfo;
                if (info.FreezePanes)
                {
                    // Unfreeze the panes
                    worksheet.WindowInfo.SplitColumns = 0;
                    worksheet.WindowInfo.SplitRows = 0;
                    info.FreezePanes = false;
                }
                else
                {
                    // Freeze the panes.  Defaults to freezing at the current row/column, so no need to set that before freezing.
                    info.FreezePanes = true;
                }
            });
        }

        private void autoFitWidthToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(AutoFitWidth, "Auto-fit failed");
        }

        private void AutoFitWidth()
        {
            workbookView.WithLock(() => workbookView.RangeSelection.Columns.AutoFit());
        }

        private void defaultFontToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(SetDefaultFont, "Set default font failed");
        }

        private void SetDefaultFont()
        {
            FontDialog dlg = new()
            {
                Font = new Font(workbookView.ActiveWorkbookSet.DefaultFontName, (float)workbookView.ActiveWorkbookSet.DefaultFontSize),
                ShowApply = false,
                ShowEffects = false,
                ShowHelp = false
            };
            DialogResult result = dlg.ShowDialog(this);
            if (DialogResult.OK == result)
            {
                workbookView.WithLock(() =>
                {
                    workbookView.ActiveWorkbookSet.DefaultFontName = dlg.Font.FontFamily.Name;
                    workbookView.ActiveWorkbookSet.DefaultFontSize = dlg.Font.SizeInPoints;
                });
                Properties.Settings.Default.DefaultWorkbookFont = Utilities.Utilities.SaveStringFromFont(dlg.Font);
                try { Properties.Settings.Default.Save(); }
                catch (Exception ex) { SdApplication.SoleInstance.FriendlyError("The worksheet font changed, but the preference could not be saved.", ex, false); }
            }
        }

        private void lockSheetToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(LockSheet, "Lock sheet failed");
        }

        private void LockSheet()
        {
            workbookView.WithLock(() =>
            {
                workbookView.ActiveWorksheet.ProtectContents = !workbookView.ActiveWorksheet.ProtectContents;
                lockSheetToolStripMenuItem.Checked = workbookView.ActiveWorksheet.ProtectContents;
            });
        }

        private void workbookView_ActiveTabChanged(object sender, ActiveTabChangedEventArgs e)
        {
            DoOrSwallow(NoteActiveTabChanged);
        }

        private void NoteActiveTabChanged()
        {
            if (null != workbookView.ActiveWorksheet)
                lockSheetToolStripMenuItem.Checked = workbookView.ActiveWorksheet.ProtectContents;
        }

        private void frmSpreadsheetGear_Shown(object sender, EventArgs e)
        {
            DoOrSwallow(NoteShown);
        }

        private void NoteShown()
        {
            if (null != workbookView.ActiveWorksheet)
            {
                lockSheetToolStripMenuItem.Checked = workbookView.ActiveWorksheet.ProtectContents;
            }
            workbookView.Focus();
        }

        private void importDataToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ImportData, "Import data failed");
        }

        private static void ImportData()
        {
            DoOperation("ImportWorksheet");
        }

        private static void DoOperation(string operationName)
        {
            SdApplication.SoleInstance.DoOperation(operationName);
        }

        private void exportDataToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ExportData, "Export data failed");
        }

        private static void ExportData()
        {
            DoOperation("ExportWorksheet");
        }

        internal override void EditCopy()
        {
            workbookView.Copy();
        }

        internal override void EditCut()
        {
            workbookView.Cut();
        }

        internal override void EditPaste()
        {
            workbookView.Paste();
        }

        internal override void Print()
        {
            workbookView.Print(true);
        }

        private void cutContextMenuItem1_Click(object sender, EventArgs e)
        {
            DoOrSwallow(EditCut);
        }

        private void copyContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(EditCopy);
        }

        private void pasteContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(EditPaste);
        }

        private void pasteSpecialContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(PasteSpecial);
        }

        private void insertContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(InsertCells);
        }

        private void deleteContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(DeleteSpecial);
        }

        private void clearContentsContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(ClearSelectedCells);
        }

        private void insertCommentContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(InsertComment);
        }

        private void InsertComment()
        {
            workbookView.WithLock(() =>
            {
                if (null == workbookView.ActiveCell.Comment)
                {
                    workbookView.ActiveCell.AddComment(string.Empty);
                }
                // By now, the comment is known to exist.
                workbookView.ActiveCell.Comment.Visible = true;
            });
        }

        private void goToContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(GoToCell, "Go to cell failed");
        }

        private void findAndReplaceContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(EditReplace);
        }

        private void contextMenuStrip_Opening(object sender, CancelEventArgs e)
        {
            // If we're selecting, this cancels the selection instead of showing the menu.
            if (SdApplication.SoleInstance.SelectingData)
            {
                // NoteEndOfSelection clears both selectingData and inputtingData.  However, that's safe here, as we only get here if we're SelectingData.
                SdApplication.SoleInstance.NoteEndOfSelection(true);
                e.Cancel = true;
                return;
            }

            // If we get here, no selection is occurring
            workbookView.WithLock(() =>
            {
                IComment comment = workbookView.ActiveCell.Comment;
                insertCommentContextMenuItem.Visible = null == comment;
                deleteCommentContextMenuItem.Visible = null != comment;
                showCommentContextMenuItem.Visible = null != comment && !comment.Visible;
                hideCommentContextMenuItem.Visible = null != comment && comment.Visible;
                editCommentContextMenuItem.Visible = false; // null != comment;
            });
        }

        private void deleteCommentContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(DeleteComment);
        }

        private void DeleteComment()
        {
            workbookView.WithLock(() =>
            {
                if (null != workbookView.ActiveCell.Comment)
                    workbookView.ActiveCell.ClearComments();
            });
        }

        private void showCommentContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(ShowComment);
        }

        private void ShowComment()
        {
            workbookView.WithLock(() =>
            {
                if (null != workbookView.ActiveCell.Comment)
                    workbookView.ActiveCell.Comment.Visible = true;
            });
        }

        private void editCommentContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(EditComment);
        }

        private void EditComment()
        {
            workbookView.WithLock(() =>
            {
                if (null != workbookView.ActiveCell.Comment)
                {
                    // TODO: Do something!
                }
            });
        }

        private void hideCommentContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrSwallow(HideComment);
        }

        private void HideComment()
        {
            workbookView.WithLock(() =>
            {
                if (null != workbookView.ActiveCell.Comment)
                {
                    workbookView.ActiveCell.Comment.Visible = false;
                }
            });
        }

        private void redoToolStripMenuItem_Click(object sender, EventArgs e)
        {
            if (MdiParent is frmMain main && main.TryCalculatorEdit("redo")) return;
            DoOrWarn(EditRedo, "Couldn't redo");
        }

        internal override void EditRedo()
        {
            if (workbookView.ActiveCommandManager.CanRedo)
                workbookView.ActiveCommandManager.Redo();
        }

        // An insertion or a deletion of cells moves other cells, and formulas that refer to them follow. It goes to the command manager
        // as SpreadsheetGear's own command, whose Undo puts all of that back. UndoWrapper below saves and restores only the range it is
        // given, so it suits a command that changes nothing outside that range, and no command that moves cells. A change made without
        // the command manager is no better: the commands before it would then be undone at addresses that have since moved.
        internal static void ExecuteInsert(WorkbookView view, IRange range, InsertShiftDirection? shift = null)
        {
            CommandManager manager = view.ActiveCommandManager;
            manager.Execute(shift.HasValue ? manager.CreateCommandInsert(range, shift.Value) : manager.CreateCommandInsert(range));
        }

        internal static void ExecuteDelete(WorkbookView view, IRange range, DeleteShiftDirection? shift = null)
        {
            CommandManager manager = view.ActiveCommandManager;
            manager.Execute(shift.HasValue ? manager.CreateCommandDelete(range, shift.Value) : manager.CreateCommandDelete(range));
        }

        private const CommandRangeUndoFlags EverythingInTheRange = CommandRangeUndoFlags.AutoFilters
                                                                   | CommandRangeUndoFlags.ColumnInfo
                                                                   | CommandRangeUndoFlags.Comments
                                                                   | CommandRangeUndoFlags.FormatBorders
                                                                   | CommandRangeUndoFlags.FormatConditions
                                                                   | CommandRangeUndoFlags.Formats
                                                                   | CommandRangeUndoFlags.FormulaFixups
                                                                   | CommandRangeUndoFlags.Hyperlinks
                                                                   | CommandRangeUndoFlags.MergeState
                                                                   | CommandRangeUndoFlags.RowInfo
                                                                   | CommandRangeUndoFlags.Validation
                                                                   | CommandRangeUndoFlags.Values;

        // The write of an operation's results to the sheet, as one command of the Edit menu's Undo and Redo. The base class saves and
        // restores the columns written. When the write moves existing contents out of the way it inserts cells for the used rows, and
        // every cell to their right moves, with the formulas that refer to those cells: none of that is in what the base class saves.
        // So Undo takes the inserted cells out again first, which brings back each moved cell and each reference to one, and then lets
        // the base class restore the written columns, their widths and anything written below the inserted cells.
        private sealed class WriteDataFrameCommand : CommandRange
        {
            private readonly frmSpreadsheetGear form;
            private readonly bool isFormulae;
            private readonly int offsetForTitles;
            private readonly IRange range;
            private readonly int[] columns;
            private readonly IRange inserted; // the cells that are moved out of the way, or null
            private DataFrame frame; // kept for Redo, until the command leaves the undo history
            private string missingIndicator;
            private bool moved;

            public WriteDataFrameCommand(frmSpreadsheetGear form, DataFrame frame, bool isFormulae, string missingIndicator, IRange range, int[] columns, IRange inserted, int offsetForTitles)
                : base(range.EntireColumn)
            {
                this.form = form;
                this.frame = frame;
                this.isFormulae = isFormulae;
                this.missingIndicator = missingIndicator;
                this.range = range;
                this.columns = columns;
                this.inserted = inserted;
                this.offsetForTitles = offsetForTitles;
            }

            public override string DisplayText => "Insert data";

            protected override CommandRangeUndoFlags UndoFlags => EverythingInTheRange;

            protected override bool Execute()
            {
                if (null == frame)
                    return false;
                form.workbookView.WithLock(() =>
                {
                    // Move the existing contents out of the way if we're inserting in existing data
                    inserted?.Insert(InsertShiftDirection.Right);
                    moved = inserted != null;
                    try
                    {
                        form.WriteDataFrameInternal(frame, isFormulae, missingIndicator, range, columns, offsetForTitles);
                    }
                    catch
                    {
                        // A command that fails does not reach the undo history, so whatever it has changed by now is put back here.
                        Undo();
                        throw;
                    }
                });
                return true;
            }

            protected override bool Undo()
            {
                if (moved)
                {
                    moved = false;
                    form.workbookView.WithLock(() => inserted.Delete(DeleteShiftDirection.Left));
                }
                return base.Undo();
            }

            public override void Dispose()
            {
                frame = null;
                missingIndicator = null;
                base.Dispose();
            }
        }

        // The changes of a search and replace, as one command of the Edit menu's Undo and Redo
        private sealed class ReplaceSearchedCellsCommand : CommandRange
        {
            private readonly frmSpreadsheetGear form;
            private readonly IRange range;
            private List<(int row, int column, object value)> changes; // kept for Redo, until the command leaves the undo history

            public ReplaceSearchedCellsCommand(frmSpreadsheetGear form, IRange range, List<(int row, int column, object value)> changes)
                : base(range.EntireColumn)
            {
                this.form = form;
                this.range = range;
                this.changes = changes;
            }

            public override string DisplayText => "Search and replace";

            protected override CommandRangeUndoFlags UndoFlags => EverythingInTheRange;

            protected override bool Execute()
            {
                if (null == changes)
                    return false;
                form.workbookView.WithLock(() =>
                {
                    try
                    {
                        IValues values = (IValues)range.Worksheet;
                        foreach ((int row, int column, object value) in changes)
                        {
                            values.Clear(row, column);
                            switch (value)
                            {
                                case null:
                                case string { Length: 0 }:
                                    break;
                                case bool logical:
                                    values.SetLogical(row, column, logical);
                                    break;
                                case ValueError error:
                                    values.SetError(row, column, error);
                                    break;
                                case string text:
                                    values.SetText(row, column, text);
                                    break;
                                default:
                                    double number = Convert.ToDouble(value);
                                    if (number == Constant.MISSING || !double.IsFinite(number))
                                        values.SetText(row, column, Formatting.ASTERISK);
                                    else
                                        values.SetNumber(row, column, number);
                                    break;
                            }
                        }
                        form.Dirty = true;
                    }
                    catch
                    {
                        // A command that fails does not reach the undo history, so whatever it has changed by now is put back here.
                        Undo();
                        throw;
                    }
                });
                return true;
            }

            public override void Dispose()
            {
                changes = null;
                base.Dispose();
            }
        }

        private delegate bool WrappedExecute();

        private class UndoWrapper : CommandRange
        {
            private readonly string displayText;
            private readonly WrappedExecute wrappedExecute;

            public UndoWrapper(IRange range, string displayText, WrappedExecute wrappedExecute)
                : base(range)
            {
                this.displayText = displayText;
                this.wrappedExecute = wrappedExecute;
            }

            public override string DisplayText => displayText;

            protected override CommandRangeUndoFlags UndoFlags => EverythingInTheRange;

            protected override bool Execute()
            {
                return wrappedExecute();
            }
        }

        private void formatCellsContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ShowRangeExplorer, "Couldn't format cells");
        }

        private void ShowRangeExplorer()
        {
            workbookView.WithLock(() =>
            {
                const RangeExplorerCategoryFlags categoryFlags = RangeExplorerCategoryFlags.All;
                IWorkbookSet workbookSet = workbookView.ActiveWorkbookSet;
                RangeExplorer explorer = new(workbookSet, categoryFlags);
                explorer.Show(workbookView);
            });
        }

        private void summaryContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(DescribeColumn, "Couldn't describe column");
        }

        internal void SetUnsavedName(string childName)
        {
            Text = childName;
            workbookView.WithLock(() =>
                workbookView.ActiveWorkbook.FullName = childName);
        }

        private void exportToRToolStripMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(ExportSelectionToR, "Couldn't export selection to clipboard in R format");
        }

        private void ExportSelectionToR()
        {
            DataFrame frame = GetCellArray(0, DataAcquisitionMode.Variant, 1, 10000, "Select the data to be placed on the clipboard", null, false, false, out bool userCancelled, out bool wasPivoted, 0);
            if (userCancelled)
                return;
            StringBuilder sb = new();
            RConvert.ToR(sb, "copied.data", frame, FrameType.Long);
            Clipboard.Clear();
            Clipboard.SetText(sb.ToString(), TextDataFormat.Text);
        }

        internal void ToggleFilters()
        {
            workbookView.WithLock(() => workbookView.RangeSelection.AutoFilter());
        }

        private void renameWorksheetContextMenuItem_Click(object sender, EventArgs e)
        {
            DoOrWarn(RenameWorksheet, "Couldn't rename worksheet");
        }

        private void RenameWorksheet()
        {
            string currentWorksheetName = null;
            workbookView.WithLock(() =>
                currentWorksheetName = workbookView.ActiveSheet.Name);
            if (null != currentWorksheetName)
            {
                string newWorksheetName = SdApplication.SoleInstance.GetString("Enter new name for worksheet", "Rename Worksheet", currentWorksheetName);
                if (!string.IsNullOrWhiteSpace(newWorksheetName) && newWorksheetName != currentWorksheetName)
                {
                    workbookView.WithLock(() => workbookView.ActiveSheet.Name = newWorksheetName);
                    LearningVersion++;
                    MarkWorkbookEdited();
                }
            }
        }
    }

    public class ClipboardManglingCommandManager : CommandManager
    {
        internal ClipboardManglingCommandManager(IWorkbookSet workbookSet)
            : base(workbookSet)
        { }

        // Gets called anytime a Paste command is invoked (Ctrl+V, context menu item, WorkbookView.Paste(), etc)
        public override Command CreateCommandPaste(IRange range)
        {
            return new ClipboardManglingPasteCommand(range);
        }

        public override Command CreateCommandPasteSpecial(IRange range, PasteType pasteType, PasteOperation pasteOperation, bool skipBlanks, bool transpose)
        {
            return new DayFirstPasteSpecialCommand(range, pasteType, pasteOperation, skipBlanks, transpose);
        }
    }

    // Paste Special reads text as Paste does, whichever kind is chosen.
    public class DayFirstPasteSpecialCommand : CommandRange.PasteSpecial
    {
        public DayFirstPasteSpecialCommand(IRange range, PasteType pasteType, PasteOperation pasteOperation, bool skipBlanks, bool transpose)
            : base(range, pasteType, pasteOperation, skipBlanks, transpose)
        {
        }

        protected override bool Execute()
        {
            string text = DayFirstEntry.TextToPaste();
            if (!base.Execute())
                return false;
            if (text is not null)
                new DayFirstEntry(Range.Worksheet.Workbook.WorkbookSet.Culture).Correct(Range, text);
            return true;
        }
    }

    public class ClipboardManglingPasteCommand : CommandRange.Paste
    {
        public ClipboardManglingPasteCommand(IRange range)
            : base(range)
        {
        }

        protected override bool Execute()
        {
            string text = DayFirstEntry.TextToPaste();
            if (!PasteOrConvert())
                return false;
            // Undo puts back all cells of the paste, with those that this changes.
            if (text is not null)
                new DayFirstEntry(Range.Worksheet.Workbook.WorkbookSet.Culture).Correct(Range, text);
            return true;
        }

        private bool PasteOrConvert()
        {
            try
            {
                return base.Execute();
            }
            catch (Exception rawPasteEx)
            {
                try
                {
                    MangleClipboardIfNecessary();
                    return base.Execute();
                }
                catch (OperationCanceledException) { return false; }
                catch (Exception ex) when (ex is IOException or TimeoutException) { throw; }
                catch (Exception)
                {
                    throw new Exception("Cannot paste: the data on the clipboard is in a format that StatsDirect cannot interpret", rawPasteEx);
                }
            }
        }

        private void MangleClipboardIfNecessary()
        {
            ClipboardChecker.ConvertClipboardWithBiff5ToBiff8(true);
        }
    }
}

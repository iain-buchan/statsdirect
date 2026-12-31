// If ALLOW_OPTIONAL_UNMANAGED_CODE is defined, the application is free to use unmanaged code to get around annoyances.
// Current uses:
// - Removes flicker when swapping between maximised MDI children using tabs
#define ALLOW_OPTIONAL_UNMANAGED_CODE

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;
using StatsDirect.Configuration;
using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.UI.Properties;
using StatsDirect.Utilities;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using SpreadsheetGear.Windows.Forms;
using SpreadsheetGear;
using Color = System.Drawing.Color;
using Icon = System.Drawing.Icon;
using SystemColors = System.Drawing.SystemColors;
using StatsDirect.R;
using InvalidDataException = StatsDirect.Templates.InvalidDataException;
using System.Globalization;
using StatsDirect.TemplateProcessing;

namespace StatsDirect.UI
{
    public partial class frmMain : Form, IToolStripHost, ToolWindows.IDocumentHost
    {
        private static readonly char[] BAR = { '|' };
        private static readonly char[] EQUALS = { '=' };
        private const string USER_INPUT_TABLE_NAME = "table";

        /// <summary>
        /// The minimum amount of other decoration that must be preserved above and below the operations panel.  Forces large panels to scroll.
        /// </summary>
        private const int HEIGHT_BREATHING_SPACE = 100;

        /// <summary>
        /// The name of the parameter to be passed around a result set that contains a list of operations that have contributed to the list.
        /// </summary>
        private const string OPERATION_MEMORY_NAME = "statsdirect-operation-list";
        /// <summary>
        /// True if a child window is presently being activated via a window click - in which case we don't try to set the active window when the tab notification comes in
        /// </summary>
        private bool activatingViaWindow;
        /// <summary>
        /// A holder where we are activating a window via a tab.
        /// </summary>
        private Form mostRecentlySelectedWindow;
        /// <summary>That window was in front before one that is closing now; it was not chosen by its tab.</summary>
        private bool returningFromClosed;
        /// <summary>The open windows in the order in which they were last in front, the latest first: where a closing window returns to.</summary>
        private readonly List<StatsDirectForm> recentWindows = [];
        private StatsDirectForm lastSelectedReport;

        /// <summary>
        /// If true, a grid selection is in progress
        /// </summary>
        private bool selectingData /* = false */;
        /// <summary>
        /// If true, non-grid data entry is inprogress using the top bar
        /// </summary>
        private bool inputtingData /* = false */;
        private bool okPressed /* = false */;
        private bool cancelPressed /* = false */;

        /// <summary>
        /// The index of the tab that was most recently right-clicked.
        /// Used as a way of knowing which tab was clicked after a right-click menu is used.
        /// </summary>
        private int lastClickedTabIndex = -1;

        /// <summary>
        /// A way of keeping starting parameters between operations, where follow-on operations are in use.
        /// </summary>
        private ParameterBag knownParameters;

        /// <summary>
        /// A way of passing the ambient parameters into the visibility checks.
        /// This should be null except during a FillCombinedParameters call.
        /// </summary>
        private ParameterBag fillCombinedParametersContext;

        private List<ToolStripMenuItem> recentFileEntries;

        private object lastSeenMenuItemTag;

        PanelType currentPanelType;
        /// <summary>What stands above the documents.  The bar that asks for cells outlasts <see cref="currentPanelType"/> once it has its answer.</summary>
        PanelType panelInView;
        private bool answeredBarStays;
        private Action selectionBarGoes;
        readonly Stack<PanelType> panelTypeStack;

        private Operation mostRecentOperation;
        private bool settingUpSubOperations /* = false */;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal bool InsideSubformClose { get; set; }
        /// <summary>
        /// Keep a count of panel pops during a close operation, so that (if necessary) we can fix up the panels after a cancel.
        /// </summary>
        private int pendingPanelPops /* = 0 */;

        // Record the running scale factor used, for sizing controls we add dynamically where they don't do it themselves
        internal SizeF currentScaleFactor { get; private set; }

        /// <summary>
        /// Outside the debugger, the runtime cannot propagate exception through native code - the native handler gets them and fails.
        /// In two key places, exceptions are "punted" through the native code of a DoEvents loop.
        /// 1) SelectCells;
        /// 2) FillCombinedPanel.
        /// 
        /// Look for users of this variable for the gory details.
        /// Ideally the entire template system would be rebuilt to not steal the flow of control, at which point the system could be turned inside-out and there would be no need for this code (it would also work better in, say, an asp.net environment).
        /// </summary>
        private Exception puntedException;

        private enum PanelType
        {
            /// <summary>
            /// Tabs and toolstrip
            /// </summary>
            Default,
            /// <summary>
            /// Frame selection
            /// </summary>
            Selection,
            /// <summary>
            /// Data entry and follow-on operation selection
            /// </summary>
            Operations,
            /// <summary>
            /// Progress bar, label and cancel button
            /// </summary>
            Progress,
            /// <summary>
            /// Simulacrum of a Windows message box in the top dialog area
            /// </summary>
            ModalMessage
        };

        private Calculator.CalculatorView calculatorMenuTarget;
        private readonly ToolStripDropDownButton analyseWorksheetButton;
        private Action<WorksheetCommand> worksheetMethodReview;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal bool ShowOpeningDialog { get; set; } = true;
        internal bool TryCalculatorEdit(string command) =>
            calculatorMenuTarget?.TryEdit(command, true) ?? SdApplication.SoleInstance.CalculatorView?.TryEdit(command) ?? false;

        public frmMain()
        {
            currentScaleFactor = new SizeF(1f, 1f);
            InitializeComponent();
            tabWindows.DrawMode = TabDrawMode.OwnerDrawFixed;
            tabWindows.DrawItem += DrawWindowTab;
            tabWindows.SelectedIndexChanged += (_, _) => tabWindows.Invalidate();
            InitializeLearningCommands();
            // A menu temporarily owns keyboard focus. Remember its edit target
            // until Click has run, instead of editing the underlying worksheet.
            mnuMain.MenuActivate += (_, _) =>
            {
                var calculator = SdApplication.SoleInstance.CalculatorView;
                // WinForms can raise MenuActivate again as the menu takes
                // focus. Keep the target captured by the first activation.
                if (calculator?.ContainsFocus == true) calculatorMenuTarget = calculator;
            };
            // Arrow keys in the row of tabs choose a window; Enter or Space goes into it.
            tabWindows.PreviewKeyDown += (_, e) => e.IsInputKey |= e.KeyData is Keys.Enter or Keys.Space;
            tabWindows.KeyDown += (_, e) => { if (e.KeyData is Keys.Enter or Keys.Space) { e.SuppressKeyPress = true; TabsOnlyPassing(); } };
            mnuMain.MenuDeactivate += (_, _) =>
            {
                if (IsHandleCreated && !IsDisposed)
                    BeginInvoke(new Action(() => calculatorMenuTarget = null));
            };
            // A report, the R window, Help and Learning are pages of another process: see PageMenus.
            PageMenus.Watch(mnuMain);
            // Reports and scripts own their document toolbars. This bar serves the worksheet.
            var undoButton = DocumentToolbar.Button("Undo", "undo", (_, _) => EditHistory(false), "Ctrl+Z");
            var redoButton = DocumentToolbar.Button("Redo", "redo", (_, _) => EditHistory(true), "Ctrl+Y");
            var picker = new WorksheetCommandPicker();
            var analyseButton = analyseWorksheetButton = DocumentToolbar.DropDownButton("Analyse", "analyse", picker);
            frmSpreadsheetGear CurrentWorksheet() =>
                mnuMain.Enabled && !InOperation ? ActiveMdiChild as frmSpreadsheetGear : null;
            var askAiButton = DocumentToolbar.Button("AI Assist", "ai", (_, _) =>
            {
                if (CurrentWorksheet() is frmSpreadsheetGear worksheet) Learning.ShowWorksheetAI(worksheet);
            }, labelled: true);
            askAiButton.Text = "Assist";
            var learnButton = DocumentToolbar.Button("Learn", "learn", (_, _) =>
            {
                if (CurrentWorksheet() != null) Learning.Show(false);
            }, labelled: true);
            Form methodWorksheet = null;
            int methodOpening = 0;
            bool CanChooseMethod() => methodWorksheet is IGrid && methodWorksheet == ActiveMdiChild
                && mnuMain.Enabled && !InOperation;

            analyseButton.DropDownOpening += (_, _) =>
            {
                var worksheet = methodWorksheet = ActiveMdiChild;
                var review = worksheetMethodReview;
                int opening = ++methodOpening;
                if (!CanChooseMethod()) return;
                picker.Prepare(WorksheetCommands(), this, analyseButton, command =>
                {
                    if (IsDisposed || Disposing || !IsHandleCreated) return;
                    BeginInvoke(() =>
                    {
                        if (IsDisposed || Disposing || opening != methodOpening || ActiveMdiChild != worksheet
                            || !command.CanRun || !mnuMain.Enabled || InOperation) return;
                        if (review != null) review(command);
                        else command.Item.PerformClick();
                    });
                });
            };
            picker.Opening += (_, e) => e.Cancel = !CanChooseMethod();
            picker.HelpSearchRequested += query => BeginInvoke(() => SdApplication.SoleInstance.SearchHelp(this, query));
            picker.Closed += (_, e) =>
            {
                if (e.CloseReason != ToolStripDropDownCloseReason.Keyboard || !CanChooseMethod()) return;
                var parent = analyseButton.GetCurrentParent();
                if (parent == toolStrip) { toolStrip.Focus(); analyseButton.Select(); }
                else if (toolStrip.Visible) { toolStrip.Focus(); toolStrip.OverflowButton.Select(); }
            };
            Disposed += (_, _) =>
            {
                if (picker.Visible) picker.Close();
                picker.Dispose();
            };
            toolStrip.Items.Clear();
            toolStrip.Items.AddRange(new ToolStripItem[] {
                DocumentToolbar.Button("Save", "save", saveToolStripButton_Click, "Ctrl+S"), new ToolStripSeparator(),
                undoButton, redoButton, new ToolStripSeparator(),
                DocumentToolbar.Button("Cut", "cut", cutToolStripButton_Click, "Ctrl+X"),
                DocumentToolbar.Button("Copy", "copy", copyToolStripButton_Click, "Ctrl+C"),
                DocumentToolbar.Button("Paste", "paste", pasteToolStripButton_Click, "Ctrl+V"),
                DocumentToolbar.Button("Find", "find", (_, _) => SdApplication.SoleInstance.ActiveWindow?.EditFind(), "Ctrl+F"),
                new ToolStripSeparator(),
                analyseButton,
                DocumentToolbar.Button(WorksheetRPrompt.InternalTitle, "r", (_, _) => OpenWorksheetR(false)),
                DocumentToolbar.Button(WorksheetRPrompt.ExternalTitle, "rPlus", (_, _) => OpenWorksheetR(true)),
                new ToolStripSeparator(),
                learnButton, askAiButton,
                DocumentToolbar.Button("Help", "help", helpToolStripButton_Click, "F1", labelled: true)
            });
            DocumentToolbar.Configure(toolStrip, () => {
                var document = ActiveMdiChild as StatsDirectForm;
                var calculator = SdApplication.SoleInstance.CalculatorView;
                undoButton.Enabled = calculator?.ContainsFocus == true ? calculator.Expression.CanUndo : document?.CanUndo == true;
                redoButton.Enabled = calculator?.ContainsFocus == true ? calculator.Expression.CanRedo : document?.CanRedo == true;
                askAiButton.Enabled = learnButton.Enabled = CurrentWorksheet() != null;
            });
            toolbarShown = ToolbarShownFor(ActiveMdiChild);
            MdiChildActivate += (_, _) =>
            {
                if (picker.Visible && methodWorksheet != ActiveMdiChild) picker.Close(ToolStripDropDownCloseReason.AppFocusChange);
                toolbarShown = ToolbarShownFor(ActiveMdiChild);
                FitWindowTabsToText();   // the panel above the windows gives up the toolbar's height while it is hidden
            };
            tipBatch.SetToolTip(chkBatchMode, "Start another run after this one. StatsDirect will ask for new data.");
            panelTypeStack = new Stack<PanelType>();
            ShowPanel(PanelType.Default, false);
            UpdateFileList();
        }

        internal void ChooseWorksheetCommand(Action<WorksheetCommand> review)
        {
            CheckWorksheetCommandReady();
            if (analyseWorksheetButton.DropDown.Visible)
                throw new InvalidOperationException("Close the method picker before opening another.");
            worksheetMethodReview = review;
            try { analyseWorksheetButton.ShowDropDown(); }
            finally { worksheetMethodReview = null; }
        }

        /// <summary>
        /// Raised when an analysis has run to completion, from inside the code that ran it and before any further analysis
        /// that it suggests opens in its place. A handler must not throw and must queue any work of its own: that work then
        /// runs once the code has returned, or while a further analysis waits for the user.
        /// </summary>
        internal event Action<Operation> AnalysisCompleted;

        internal void OpenReviewedWorksheetCommand(WorksheetCommand command)
        {
            CheckWorksheetCommandReady();
            if (!WorksheetCommands().Any(item => ReferenceEquals(item.Item, command.Item) && item.Id == command.Id && item.CanRun))
                throw new InvalidOperationException("This method is unavailable. Choose another analysis.");
            command.Item.PerformClick();
        }

        private void CheckWorksheetCommandReady()
        {
            if (IsDisposed || Disposing || ActiveMdiChild is not frmSpreadsheetGear || !mnuMain.Enabled
                || InOperation || LearningCalculationRunning)
                throw new InvalidOperationException("Activate the worksheet and finish the current task before choosing a method.");
        }

        internal WorksheetCommand[] WorksheetCommands()
        {
            var commands = new List<WorksheetCommand>();
            foreach (string name in new[] { "Analysis", "Data", "Graphics" })
            {
                foreach (var menu in mnuMain.Items.OfType<ToolStripMenuItem>())
                {
                    if (menu.Available && MenuLabel(menu) == name)
                        AddCommands(menu.DropDownItems, [name]);
                }
            }
            return commands.ToArray();

            void AddCommands(ToolStripItemCollection items, string[] groups)
            {
                foreach (var item in items.OfType<ToolStripMenuItem>())
                {
                    if (!item.Available) continue;
                    string label = MenuLabel(item);
                    if (item.HasDropDownItems)
                    {
                        AddCommands(item.DropDownItems, [.. groups, label]);
                    }
                    else if (ToTagObject(item) is Dictionary<string, string> tags && tags.TryGetValue("operation", out string operation))
                    {
                        commands.Add(new WorksheetCommand(item, label, groups, operation));
                    }
                    else if (item.Name is "calculatorMenuItem" or PropensityMenuItem)
                    {
                        // Neither is run as an operation: each opens a tool of its own.
                        commands.Add(new WorksheetCommand(item, label, groups, ""));
                    }
                }
            }
        }

        private static string MenuLabel(ToolStripItem item) =>
            item.Text.Replace("&&", "\0").Replace("&", "").Replace("\0", "&");

        private void exitToolStripMenuItem_Click(object sender, EventArgs e)
        {
            Close();
        }

        private void AddTemplates()
        {
            SDMenuItem rootItem = LoadMenuItems(Path.Combine(SDConfiguration.InstallationDirectory, Settings.Default.MenuFileName));
            foreach (SDMenuItem sdMenuItem in rootItem.SubItems)
            {
                ToolStripItem menuItem = MakeMenuItem(sdMenuItem);
                menuItem.MergeAction = MergeAction.Replace;
                mnuMain.Items.Insert(mnuMain.Items.IndexOf(windowToolStripMenuItem), menuItem);
            }

            SDMenuItem userDefinedItem = UserMenuItems();
            if (null != userDefinedItem)
            {
                ToolStripItem userDefinedMenuItem = MakeMenuItem(userDefinedItem);
                userDefinedMenuItem.MergeAction = MergeAction.Replace;
                mnuMain.Items.Insert(mnuMain.Items.IndexOf(windowToolStripMenuItem), userDefinedMenuItem);
            }

            // #844: Templates can be loaded with windows open (the Excel link add-in did that, before it was retired).  Make sure that menus are set up for the active window if there is one.
            if (ActiveMdiChild is StatsDirectForm)
                SdApplication.SoleInstance.NoteFormActivated((WindowInformation)ActiveMdiChild.Tag);
            else
                SetMenuVisibility(false);
        }

        /// <summary>Only worksheets use the main bar; reports and scripts each own one toolbar.</summary>
        internal static bool ToolbarShownFor(Form active) => active is IGrid;
        private bool toolbarShown = true;

        /// <summary>The height of the panel above the windows: the gap, the tabs and the toolbar when it shows.</summary>
        internal static int TopPanelHeight(int gap, int tabHeight, int toolbarHeight, bool toolbarShown) => gap + tabHeight + (toolbarShown ? toolbarHeight : 0);

        internal void SetMenuVisibility(bool isGridVisible)
        {
            foreach (ToolStripItem item in mnuMain.Items)
            {
                SetMenuVisibility(item, isGridVisible);
            }
        }

        private static bool SetMenuVisibility(ToolStripItem item, bool isGridVisible)
        {
            // Do the sub-items first; this gives us a chance to detect the case of all sub-items being disabled.
            bool atLeastOneSub = false;
            bool atLeastOneSubVisible = false;
            if (item is ToolStripMenuItem)
            {
                foreach (ToolStripItem subItem in ((ToolStripMenuItem)item).DropDownItems)
                {
                    atLeastOneSub = true;
                    atLeastOneSubVisible |= SetMenuVisibility(subItem, isGridVisible);
                }
            }

            bool enabledViaGrid = true;
            object tagObject = ToTagObject(item);
            if (tagObject is Dictionary<string, string> tagDictionary)
            {
                if (tagDictionary.TryGetValue("operation", out string operationName))
                {
                    Operation operation = TemplateFactory.Operations[operationName]; // TODO: User operations
                    enabledViaGrid = isGridVisible || !operation.RequiresGrid;
                }
            }

            item.Enabled = enabledViaGrid && (atLeastOneSubVisible || !atLeastOneSub);
            return item.Enabled;
        }

        private static object ToTagObject(ToolStripItem item)
        {
            object o = item?.Tag;

            if (o == null)
                return null;

            // Check for one of our specially formatted key-value strings
            if (o is string s)
            {
                if (s.StartsWith("#{") && s.EndsWith("}"))
                    return ToTagObject(s);
            }

            return o;
        }

        private static object ToTagObject(string s)
        {
            Dictionary<string, string> output = new();
            string trimmedS = s.Substring(2, s.Length - 3);
            string[] pairs = trimmedS.Split(BAR);
            foreach (string pairString in pairs)
            {
                string[] keyValue = pairString.Split(EQUALS);
                if (keyValue.Length == 2)
                    output[keyValue[0]] = keyValue[1];
            }
            return output;
        }

        private ToolStripItem MakeMenuItem(SDMenuItem sdMenuItem)
        {
            if ("-".Equals(sdMenuItem.Label))
            {
                return new ToolStripSeparator { Size = new Size(167, 6) };
            }
            ToolStripMenuItem menuItem = new()
            {
                DisplayStyle = ToolStripItemDisplayStyle.Text,
                Size = new Size(167, 22),
                Text = sdMenuItem.Label
            };
            // 167,22 is merely a convenient magic size that came from the VS2005 designer; it may not be "right", but it works.
            if (!string.IsNullOrEmpty(sdMenuItem.Tooltip))
                menuItem.ToolTipText = sdMenuItem.Tooltip;
            Dictionary<string, string> tags = new();
            if (null != sdMenuItem.Operation && TemplateFactory.Operations.ContainsKey(sdMenuItem.Operation))
            {
                tags.Add("operation", sdMenuItem.Operation);
                // menuItem.BackColor = Color.PaleGreen;
            }
            if (sdMenuItem.Help?.ChmId != null)
            {
                // Prevent string injection into tags
                int chmId = int.Parse(sdMenuItem.Help.ChmId);
                tags.Add("help", chmId.ToString());
            }
            menuItem.Tag = ToTagString(tags);
            if (sdMenuItem.Command == "calculator")
            {
                menuItem.Name = "calculatorMenuItem";
                // Dismiss the menu before the pane takes focus or changes layout.
                menuItem.Click += (_, _) => BeginInvoke(new Action(() => SdApplication.SoleInstance.ShowCalculator()));
            }
            else if (sdMenuItem.Command == "graphical-models")
            {
                // This is a design tool. WorksheetCommands must never offer it as an analysis.
                menuItem.Name = "graphicalModelsMenuItem";
                // The columns that are selected in the worksheet are listed in the editor, ready to become variables.
                menuItem.Click += (_, _) => BeginInvoke(new Action(() => ShowGraphicalModels(withSelection: true)));
            }
            else if (sdMenuItem.Command == "propensity-scores")
            {
                // A guided analysis in a tab of its own, not an operation. It starts with no variables chosen, whatever is
                // selected in the worksheet. WorksheetCommands offers it, so that Analyse and the assistants can find it.
                menuItem.Name = PropensityMenuItem;
                menuItem.Click += (_, _) => BeginInvoke(new Action(ShowPropensity));
            }
            else
                menuItem.Click += OperationMenuHandler;
            menuItem.MouseEnter += menuItem_MouseEnter;
            menuItem.MouseLeave += menuItem_MouseLeave;
            if (null != sdMenuItem.SubItems)
            {
                foreach (SDMenuItem subMenuItem in sdMenuItem.SubItems)
                    menuItem.DropDownItems.Add(MakeMenuItem(subMenuItem));
            }
            return menuItem;
        }

        private static string ToTagString(Dictionary<string, string> tags)
        {
            if (null == tags || tags.Count == 0)
                return null;
            StringBuilder sb = new();
            sb.Append("#{");
            bool first = true;
            foreach (KeyValuePair<string, string> pair in tags)
            {
                if (first)
                    first = false;
                else
                    sb.Append('|');
                sb.Append(pair.Key);
                sb.Append('=');
                sb.Append(pair.Value);
            }
            sb.Append('}');
            return sb.ToString();
        }

        private void menuItem_MouseLeave(object sender, EventArgs e)
        {
            lastSeenMenuItemTag = null;
        }

        private void menuItem_MouseEnter(object sender, EventArgs e)
        {
            lastSeenMenuItemTag = ToTagObject((ToolStripItem)sender);
        }

        public static SDMenuItem LoadMenuItems(string pathName)
        {
            XmlSerializer s = new(typeof(SDMenuItem));
            using TextReader r = new StreamReader(pathName);
            return (SDMenuItem)s.Deserialize(r);
        }

        public static SDMenuItem UserMenuItems()
        {
            List<SDMenuItem> items = new();

            // Not in use for 3.0 release.  TODO: Enable
            /**
            foreach (Operation operation in TemplateFactory.UserOperations)
            {
                SDMenuItem item = new SDMenuItem();
                item.Operation = operation.Names[0];
                if (operation.FriendlyNames.Count > 0)
                    item.Label = operation.FriendlyNames[0];
                else
                    item.Label = operation.Names[0];
                items.Add(item);
            }
             */
            if (0 == items.Count)
                return null;
            return new SDMenuItem { Label = "&User-defined", SubItems = items.ToArray() };
        }

        private void OperationMenuHandler(object sender, EventArgs e)
        {
#if !WATCH_EXCEPTIONS
            try
            {
#endif
            ToolStripMenuItem menuItem = (ToolStripMenuItem)sender;
            if (null != menuItem.Tag)
                Debug.Print((string)menuItem.Tag);
            object tagObject = ToTagObject(menuItem);
            if (!(tagObject is Dictionary<string, string>))
                return;
            Dictionary<string, string> tags = (Dictionary<string, string>)tagObject;
                if (!tags.TryGetValue("operation", out string operationName))
                    return;
                if (!TemplateFactory.Operations.TryGetValue(operationName, out Operation operation))
                    return;
                DoOperationWithPossibleBatching(operation);
#if !WATCH_EXCEPTIONS
            }
            catch (Exception ex)
            {
                if (InOperation)
                    PuntThroughEventLoop(ex);
                else
                    throw;
            }
#endif
        }

        /// <remarks>Almost, but not quite, a clone of DoOperation</remarks>
        private void DoOperationWithPossibleBatching(Operation operation)
        {
            // As we invoke an operation that the user might batch, we know that we're not currently batching.
            ClearBatchMode();
            try
            {
                do
                {
                    bool succeeded = DoOperationOnceOrUntilCancelled(operation, null);
                    if (!succeeded)
                        break;
                    if (chkBatchMode.Checked)
                    {
                        // Ensure the next loop doesn't start with the data that's currently highlighted.
                        if (null != SdApplication.SoleInstance
                            && null != SdApplication.SoleInstance.ActiveGrid
                            && SdApplication.SoleInstance.ActiveGrid.HasWindow)
                        {
                            ((IGrid)SdApplication.SoleInstance.ActiveGrid.Window).ClearSelection();
                        }
                    }
                    // If we're batching, then we must be doing something with grid input.  So, if we're going round again, ensure our grid is visible.
                    if (chkBatchMode.Checked)
                    {
                        if (SdApplication.SoleInstance.ActiveGrid != null)
                            SdApplication.SoleInstance.ActiveGrid.Window.Activate();
                    }
                } while (chkBatchMode.Checked);
            }
            catch (CancelCurrentOperationAndDoException ex)
            {
                if (InOperation)
                {
                    PuntThroughEventLoop(ex);
                }
                else
                {
                    throw;
                }
            }
#if !WATCH_EXCEPTIONS
            catch (Exception ex)
            {
                SdApplication.SoleInstance.EraseAnyOutstandingParameters();
                SdApplication.SoleInstance.FriendlyError(string.Format("Error while running operation '{0}'", operation.Name), ex, false);
            }
#endif
        }

        /// <summary>Ends "Start another run": a full report refused the result of this run, so the batch ends here rather than clearing the
        /// worksheet's selection and asking for new data with nothing delivered (the Mac's finding in Codex's retest of the report limit).</summary>
        internal void EndBatchRuns() => ClearBatchMode();

        private void ClearBatchMode()
        {
            chkBatchMode.Checked = false;
            // Ensure there are no remembered batch details
            SdApplication.SoleInstance.ClearBatchMode();
        }

        public void DoOperation(string operationName)
        {
            try
            {
                Operation operation = TemplateFactory.Operations[operationName];
                SdApplication.SoleInstance.DoOperationOnceOrUntilCancelled(operation, null);
            }
            catch (CancelCurrentOperationAndDoException ex)
            {
                if (InOperation)
                {
                    PuntThroughEventLoop(ex);
                }
                else
                {
                    throw;
                }
            }
#if !WATCH_EXCEPTIONS
            catch (Exception ex)
            {
                SdApplication.SoleInstance.EraseAnyOutstandingParameters();
                SdApplication.SoleInstance.FriendlyError(string.Format("Error while running operation '{0}'", operationName), ex, false);
            }
#endif
        }

        /// <summary>
        /// Create and add a new grid window
        /// </summary>
        internal StatsDirectForm CreateGrid()
        {
            return CreateGrid(null);
        }

        /// <summary>
        /// Create and add a new grid window
        /// </summary>
        internal StatsDirectForm CreateGrid(string unsavedName)
        {
            // Make and add the child window
            using (new WaitCursor())
            {
                frmSpreadsheetGear child = new();
                child.SetUnsavedName(unsavedName ?? child.Text + " " + SdApplication.SoleInstance.GetGridNumber());
                SetUpForm(child);
                return child;
            }
        }

        internal StatsDirectForm FindOrOpenGrid(string filename)
        {
            foreach (WindowInformation wi in SdApplication.SoleInstance.Windows)
            {
                if (wi.IsFile(filename))
                    return wi.Window;
            }
            // If we get here, no existing grid has the file open - we'll have to reopen it if we can.

            // Check that the grid was, in fact, a file.  If it doesn't contain a directory separator, it wasn't - it was therefore almost certainly never saved and we can't recover it.
            if (filename.IndexOf(Path.DirectorySeparatorChar) < 0)
                return null;
            return CreateGrid(filename, true, null);
        }

        internal StatsDirectForm CreateGrid(string filename, bool isTempFile, string nameToDisplay)
        {
            using (new WaitCursor())
            {
                if (!isTempFile)
                    foreach (var child in MdiChildren)
                        if (child is frmSpreadsheetGear grid && grid.HasSource(filename))
                        {
                            if (grid.WindowState == FormWindowState.Minimized) grid.WindowState = FormWindowState.Normal;
                            grid.Activate();
                            return grid;
                        }
                StatsDirectForm newGrid = CreateGrid(nameToDisplay);
                bool opened = false;
                try
                {
                    opened = newGrid.OpenFile(filename, isTempFile, nameToDisplay);
                    if (opened && newGrid is frmSpreadsheetGear { GraphicalModels.HasModels: true } linked)
                        BeginInvoke(new Action(() =>
                        {
                            // The workbook stays in front: the Graphical Model Designer tab opens behind it.
                            if (!IsDisposed && !linked.IsDisposed && ActiveMdiChild == linked)
                                ShowGraphicalModels(inFront: false);
                        }));
                    if (!isTempFile)
                        SdApplication.SoleInstance.NoteRecentFile(filename, opened);
                }
                catch (OperationCanceledException) { }
                catch (IOException ex)
                {
                    SdApplication.SoleInstance.FriendlyError("Couldn't open spreadsheet", ex, true);
                    SdApplication.SoleInstance.NoteRecentFile(filename, false);
                }
                finally
                {
                    if (!opened)
                    {
                        newGrid.Close();
                        SdApplication.SoleInstance.NoteFormClosing(newGrid, new FormClosingEventArgs(CloseReason.None, false));
                    }
                }
                return opened ? newGrid : null;
            }
        }

        /// <summary>
        /// Create and add a new report window
        /// </summary>
        internal StatsDirectForm CreateReport()
        {
            // Make and add the child window
            using (new WaitCursor())
            {
                StatsDirectForm child = new frmReportWebView();
                string childName = child.Text + " " + SdApplication.SoleInstance.GetReportNumber();
                child.Text = childName;
                SetUpForm(child);
                return child;
            }
        }

        internal StatsDirectForm CreateReport(string filename, bool isTempFile)
        {
            StatsDirectForm newReport = CreateReport();
            bool opened = false;
            try
            {
                opened = newReport.OpenFile(filename, isTempFile, null);
                if (!isTempFile)
                    SdApplication.SoleInstance.NoteRecentFile(filename, opened);
            }
            catch (IOException ex)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't open report", ex, true);
                SdApplication.SoleInstance.NoteRecentFile(filename, false);
            }
            if (!opened)
            {
                newReport.Close();
                SdApplication.SoleInstance.NoteFormClosing(newReport, new FormClosingEventArgs(CloseReason.None, false));
            }
            return opened ? newReport : null;
        }

        /// <summary>
        /// Create and add a new script window
        /// </summary>
        internal StatsDirectForm CreateScriptWindow()
        {
            // Make and add the child window
            using (new WaitCursor())
            {
                frmScript child = new();
                string childName = child.Text + " " + SdApplication.SoleInstance.GetScriptWindowNumber();
                child.Text = childName;
                SetUpForm(child);
                return child;
            }
        }

        internal StatsDirectForm CreateScriptWindow(string filename, bool isTempFile)
        {
            StatsDirectForm newScriptWindow = CreateScriptWindow();
            bool opened = false;
            try
            {
                opened = newScriptWindow.OpenFile(filename, isTempFile, null);
                if (!isTempFile)
                    SdApplication.SoleInstance.NoteRecentFile(filename, opened);
            }
            catch (WorksheetDataUnavailableException)
            {
                // The user was told the script's worksheet data file could not be read, and chose to leave the script closed.
            }
            catch (OperationCanceledException) { /* Declined recovery. Leave the script and the recent-file list alone. */ }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't open script", ex, true);
                SdApplication.SoleInstance.NoteRecentFile(filename, false);
            }
            finally
            {
                if (!opened)
                {
                    newScriptWindow.Close();
                    SdApplication.SoleInstance.NoteFormClosing(newScriptWindow, new FormClosingEventArgs(CloseReason.None, false));
                }
            }
            return opened ? newScriptWindow : null;
        }

        /// <summary>
        /// Opens a saved R session in a new R window: its Script, what its Console showed, and R's variables, loaded into a fresh R.
        /// Nothing is run again.  A session this StatsDirect saved opens directly; for any other the user is first asked about its
        /// variables, for loading them can run code, and may open the session without them.
        /// </summary>
        private bool OpenRSession(string path)
        {
            string folder = null;
            StatsDirectForm window = null;
            bool opened = false;
            try
            {
                folder = StatsDirect.Utilities.TemporaryWorkspace.Create(frmScript.SessionFolderPrefix);
                var content = StatsDirect.R.Interactive.RSessionFile.Read(path, folder);
                bool load = content.Workspace != null;
                if (load && !StatsDirect.R.Interactive.RSessionFile.IsKnown(content.Hash))
                {
                    DialogResult answer = frmScript.AskToLoadVariables(path);
                    if (answer == DialogResult.Cancel) return false;
                    load = answer == DialogResult.Yes;
                }
                window = CreateScriptWindow();
                ((frmScript)window).OpenSession(path, content, folder, load);
                opened = true;
                SdApplication.SoleInstance.NoteRecentFile(path, true);
            }
            catch (WorksheetDataUnavailableException) { }
            catch (OperationCanceledException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't open R session", ex, true);
                SdApplication.SoleInstance.NoteRecentFile(path, false);
            }
            finally
            {
                if (!opened)
                {
                    StatsDirect.Utilities.TemporaryWorkspace.Release(folder ?? "");
                    if (window != null)
                    {
                        window.Close();
                        SdApplication.SoleInstance.NoteFormClosing(window, new FormClosingEventArgs(CloseReason.None, false));
                    }
                }
            }
            return opened;
        }

        private static readonly Dictionary<bool, Icon> documentIcons = new();

        /// <summary>
        /// The picture that a document shows at the left of the menus, in the size of the display's small icons: a sheet for worksheets and scripts, the
        /// program's own for the others. Windows Forms takes the nearest size that the icon holds, which on a display at 250% was 48 pixels for a report
        /// and 16 for a worksheet. The row of the menus was then taller for a report, and the tabs and the document moved whenever one followed the other.
        /// </summary>
        private Icon DocumentIcon(StatsDirectForm child)
        {
            bool sheet = child is frmSpreadsheetGear or frmScript;
            if (documentIcons.TryGetValue(sheet, out Icon icon)) return icon;
            Size size = SystemInformation.SmallIconSize;
            icon = new Icon(sheet ? child.Icon : Icon, size);
            if (icon.Size != size)
            {
                using Bitmap nearest = icon.ToBitmap();
                using Bitmap picture = new(size.Width, size.Height);
                using (Graphics graphics = Graphics.FromImage(picture))
                {
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    graphics.DrawImage(nearest, new Rectangle(Point.Empty, size));
                }
                icon.Dispose();
                icon = Icon.FromHandle(picture.GetHicon());   // kept, with its handle, for as long as the program runs
            }
            return documentIcons[sheet] = icon;
        }

        /// <summary>
        /// Create and add a new grid window
        /// </summary>
        private void SetUpForm(StatsDirectForm child)
        {
            // The window changes once, when the document is ready.  Painted on the way, the document in front became small, with a title bar of its own,
            // and the tabs were emptied and moved before the new one had filled its place.
            DrawingControl.SuspendDrawing(this);
            try { SetUpFormUnseen(child); }
            finally { DrawingControl.ResumeDrawing(this); }
        }

        private void SetUpFormUnseen(StatsDirectForm child)
        {
            using (new WaitCursor())
            {
                // Make and add the child window
                child.Icon = DocumentIcon(child);
                child.MdiParent = this;

                // Make and add the corresponding tab(page)
                TabPage tabPage = new(child.Text) { ToolTipText = child.Path ?? child.Text };
                // Imported and example documents can acquire their display name after
                // their tab is created. Keep every document's tab tied to its title.
                child.TextChanged += (_, _) =>
                {
                    if (tabPage.IsDisposed) return;
                    tabPage.Text = child.Text;
                    tabPage.ToolTipText = child.Path ?? child.Text;
                };
                tabWindows.TabPages.Add(tabPage);
                tabWindows.SelectedTab = tabPage;
                TabsOnlyPassing();
                // A tab chosen a moment ago is brought to the front by a posted call (ActivateWindowViaTab), and so is the tab
                // that a closing window returns to. A window opened before that call has run is the newer choice: without
                // this, the earlier tab's window came to the front again, over the window just opened.
                mostRecentlySelectedWindow = null;

                // Store the information about the window
                WindowInformation info = new() { TabPage = tabPage, Window = child };
                child.Tag = info;
                tabPage.Tag = info;
                SdApplication.SoleInstance.AddWindow(info);
                if (child is IReport) lastSelectedReport = child;

                // Update the display
                closeToolStripMenuItem.Enabled = tabWindows.TabPages.Count > 0;
                child.WindowState = FormWindowState.Maximized;
                child.Show();
                // Work around an unpleasant glitch in the framework that stops maximised windows showing their icons when first shown.
                // From http://www.xtremedotnettalk.com/showthread.php?t=94923
                if (mnuMain.Items[0].GetType().Name == "SystemMenuItem")
                    mnuMain.Items[0].Image = child.Icon.ToBitmap();
            }
        }

        private void newGridToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                CreateGrid();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Creating a new grid failed due to an internal error", ex, false);
            }
        }

        private void DrawWindowTab(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= tabWindows.TabCount) return;

            // Leave a gap inside the native tab bounds: selected tabs otherwise
            // overlap their neighbours, obscuring the dividing lines.
            Rectangle bounds = e.Bounds;
            int gap = tabWindows.LogicalToDeviceUnits(2);
            bounds.Inflate(-gap, -gap);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            bool selected = e.Index == tabWindows.SelectedIndex;
            bool highContrast = SystemInformation.HighContrast;
            Color background = selected
                ? (highContrast ? SystemColors.Highlight : SystemColors.Window)
                : SystemColors.Control;
            Color foreground = selected
                ? (highContrast ? SystemColors.HighlightText : SystemColors.WindowText)
                : SystemColors.ControlText;
            Color border = selected ? SystemColors.Highlight
                : (highContrast ? SystemColors.WindowText : SystemColors.ControlDark);
            int lineWidth = tabWindows.LogicalToDeviceUnits(1);

            using (var fill = new SolidBrush(background))
                e.Graphics.FillRectangle(fill, bounds);
            using (var pen = new Pen(border, lineWidth))
                e.Graphics.DrawRectangle(pen, bounds.X, bounds.Y, bounds.Width - lineWidth, bounds.Height - lineWidth);
            if (selected)
            {
                using var accent = new SolidBrush(border);
                e.Graphics.FillRectangle(accent, bounds.X, bounds.Y, bounds.Width, tabWindows.LogicalToDeviceUnits(3));
            }

            Rectangle textBounds = Rectangle.Inflate(bounds, -tabWindows.LogicalToDeviceUnits(4), -lineWidth);
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
            if (tabWindows.RightToLeft == RightToLeft.Yes) flags |= TextFormatFlags.RightToLeft;
            TextRenderer.DrawText(e.Graphics, tabWindows.TabPages[e.Index].Text, e.Font, textBounds, foreground, flags);
            if (tabWindows.Focused && (e.State & (DrawItemState.Focus | DrawItemState.NoFocusRect)) == DrawItemState.Focus)
                ControlPaint.DrawFocusRectangle(e.Graphics, textBounds, foreground, background);
        }

        private void tabWindows_Selecting(object sender, TabControlCancelEventArgs e)
        {
            try
            {
                // If there are no tabs to activate, the tab page will be null - in which case we need to do nothing
                if (null == e.TabPage)
                    return;

                WindowInformation info = (WindowInformation)e.TabPage.Tag;
                // The tab may be asked to activate while it is still being set up, hence before it has an associated window.  Handle that case.
                if (null != info && info.HasWindow && !activatingViaWindow)
                {
                    ActivateWindowViaTab(info.Window);
                }
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Swapping windows failed due to an internal error", ex, false);
            }
        }

        private void ActivateWindowViaTab(StatsDirectForm window)
        {
            // Defer activation until after the tab's processing finishes, as otherwise the tab forcibly grabs the focus back after we can't do anything about it.
            // A posted call comes before the next key or click. The timer that did this came after them, and the window took the keyboard from
            // wherever the user had gone meanwhile.
            mostRecentlySelectedWindow = window;
            if (IsHandleCreated) BeginInvoke(ActivateChosenWindow);
        }

        private void ActivateChosenWindow()
        {
            var window = mostRecentlySelectedWindow;
            mostRecentlySelectedWindow = null;
            returningFromClosed = false;
            try
            {
                if (window is { IsDisposed: false })
                {
                    // An arrow key in the row: its next arrow key is meant for the row too, not for the window that comes forward now.
                    bool held = tabWindows.Focused && !tabsOnlyPassing;
                    ActivateMdiChild(window);
                    if (held) tabWindows.Focus();
                }
                BeginInvoke(KeyboardFromTabs);
            }
            catch (Exception ex)
            {
                EatException(ex);
            }
        }

        /// <summary>
        /// The row of tabs takes the keyboard whenever a tab is selected in it, also when the window was chosen in the Window menu or by the
        /// program, when the tab in front is clicked, and when this window comes back to the front. The document in front has it back then.
        /// Someone who goes to the row with the keyboard or a screen reader stays there and can choose another tab.
        /// </summary>
        private void TabsOnlyPassing()
        {
            tabsOnlyPassing = true;
            if (IsHandleCreated) BeginInvoke(KeyboardFromTabs);
        }
        private bool tabsOnlyPassing, tabsHeld;

        private void KeyboardFromTabs()
        {
            // A window chosen by its tab is still to come to the front, and takes the keyboard then.
            if (mostRecentlySelectedWindow != null) return;
            if (tabsOnlyPassing && tabWindows.Focused) KeyboardToDocument();
            tabsOnlyPassing = false;
        }

        protected override void OnDeactivate(EventArgs e)
        {
            tabsHeld = tabWindows.Focused && !tabsOnlyPassing;
            base.OnDeactivate(e);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (!tabsHeld) TabsOnlyPassing();
        }

        /// <summary>The open worksheet window that was in front last.</summary>
        internal frmSpreadsheetGear LastWorksheet => recentWindows.OfType<frmSpreadsheetGear>().FirstOrDefault(w => !w.IsDisposed);

        /// <summary>A tool beside the documents, or in a window of its own, has the keyboard.</summary>
        internal bool ToolHasKeyboard => Controls.Cast<Control>().Any(c => c.Tag is ToolWindows.ToolDockHost && c.ContainsFocus) ||
            Application.OpenForms.OfType<ToolWindows.ToolWindow>().Any(f => f.ContainsFocus);

        /// <summary>The document in front has the keyboard: typing goes on where its caret or its cell is.</summary>
        public void KeyboardToDocument()
        {
            switch (ActiveMdiChild)
            {
                case frmScript script: script.TakeKeyboard(); break;
                case IFindTarget { FindUnavailable: false } text: text.FocusContent(); break;
                case frmGraphicalModels designer: designer.View.TakeKeyboard(); break;
                case frmPropensity guide: guide.TakeKeyboard(); break;
                case StatsDirect.UI.Learning.LearningView { NeedsRecovery: false } lessons: lessons.Browser.Focus(); break;
                case IGrid: FindGridOrNull(ActiveMdiChild)?.Focus(); break;
            }
        }

        internal void RemoveWindow(StatsDirectForm window)
        {
            if (lastSelectedReport == window) lastSelectedReport = null;
            TabPage closing = window.WindowInformation.TabPage;
            bool inFront = tabWindows.SelectedTab == closing;
            recentWindows.Remove(window);
            // A TabControl selects its first tab when the selected one is removed, and that selection used to bring the first
            // window to the front whatever the user had been doing. The window to return to is the one that was in front before
            // the closing one, so the row's own choice is kept from activating anything and the earlier window is chosen here.
            bool viaWindow = activatingViaWindow;
            activatingViaWindow = viaWindow || inFront;
            try { RemoveTab(closing); }
            finally { activatingViaWindow = viaWindow; }
            if (!inFront) return;
            var earlier = recentWindows.FirstOrDefault(w => !w.IsDisposed && w.WindowInformation?.TabPage is { } tab && tabWindows.TabPages.Contains(tab));
            if (earlier != null) tabWindows.SelectedTab = earlier.WindowInformation.TabPage;
            // The tab chosen may be the one the row had already selected, which raises no event: activate its window either way.
            if (tabWindows.SelectedTab?.Tag is WindowInformation { HasWindow: true } info)
            {
                ActivateWindowViaTab(info.Window);
                // Until the closed window is gone, Windows brings forward one of its own choosing. What is brought forward later has been chosen.
                returningFromClosed = true;
                window.Disposed += (_, _) => returningFromClosed = false;
            }
            TabsOnlyPassing();
        }

        private void RemoveTab(TabPage tabPage)
        {
            if (tabWindows.TabPages.Contains(tabPage))
                tabWindows.TabPages.Remove(tabPage);
            closeToolStripMenuItem.Enabled = tabWindows.TabPages.Count > 0;
        }

        private void closeTabToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WindowInformation lastClickedTab = TabStripLastClickedTab();
                lastClickedTab?.Window.Close();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Closing the tab failed due to an internal error", ex, false);
            }
        }

        private WindowInformation TabStripLastClickedTab()
        {
            if (lastClickedTabIndex >= 0)
            {
                return (WindowInformation)tabWindows.TabPages[lastClickedTabIndex].Tag;
            }
            return null;
        }

        /// <summary>
        /// A window has been activated and wants to synchronise its tab.
        /// Ensure the specified tab is activated, carefully avoiding recursive activation chaos if we're already selecting the window via the tab.
        /// </summary>
        /// <param name="tabPage"></param>
        internal void EnsureTabSelected(TabPage tabPage)
        {
            var window = (tabPage?.Tag as WindowInformation)?.Window;
            // A tab was chosen a moment ago and another window has been chosen since: that is the newer choice, and the tab's window stays
            // where it is. While a window closes, Windows brings forward one of its own choosing, which is no choice of the user's.
            if (window != null && !returningFromClosed && window != mostRecentlySelectedWindow) mostRecentlySelectedWindow = null;
            if (tabWindows.SelectedTab != tabPage)
            {
                activatingViaWindow = true;
                tabWindows.SelectedTab = tabPage;
                activatingViaWindow = false;
                TabsOnlyPassing();
            }
            if (window is IReport) lastSelectedReport = window;
            if (window != null && (recentWindows.Count == 0 || recentWindows[0] != window))
            {
                recentWindows.Remove(window);
                recentWindows.Insert(0, window);
            }
        }

        private void newReportToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                CreateReport();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Creating a report failed due to an internal error", ex, false);
            }
        }

        private void saveToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                WindowInformation activeInfo = ActiveWindowInformation();
                activeInfo?.Window.SaveContents();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that could not be written or replaced, such as a file Windows does not let you replace: its message says what to do
                SdApplication.SoleInstance.FriendlyError("The file was not saved.", ex, false);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Save failed due to an internal error", ex, false);
            }
        }

        /// <summary>
        /// Returns the active window's WindowInformation object, or null if there is no active window or the active window has no WindowInformation.
        /// </summary>
        /// <returns>the active window's WindowInformation object, or null if there is no active window or the active window has no WindowInformation</returns>
        private WindowInformation ActiveWindowInformation()
        {
            return (WindowInformation) ActiveMdiChild?.Tag;
        }

        private bool awaitingWebReportsClose;
        private bool endingRWindows;
        // A further close is queued: the questions were answered (or needed no answer, as a clean R window that is still starting) and
        // the main window asks its children again.  Until then the close is still pending.
        private bool closeRetryQueued;
        /// <summary>A close is waiting for a report's or an R window's question.  It ends in a further close, or in <see cref="CloseCancelled"/>.</summary>
        internal bool CloseIsPending => awaitingWebReportsClose || endingRWindows || closeRetryQueued;
        /// <summary>Raised when a close that had to wait for a report's or an R window's question has left the main window open.</summary>
        internal event Action CloseCancelled;
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (endingRWindows) { e.Cancel = true; return; }
            base.OnFormClosing(e);
            if (!e.Cancel)
            {
                var views = MdiChildren.OfType<frmScript>().Select(child => child.InteractiveConsole)
                    .Where(view => view?.NeedsExitPreparation == true).ToArray();
                if (views.Length > 0)
                {
                    e.Cancel = true;
                    endingRWindows = true;
                    Enabled = false;
                    EndRWindowsAndClose(views);
                    return;
                }
            }
            // Once the user has accepted the close and placement has been saved, hide
            // the full-size frame before WinForms tears down its MDI children.
            if (!e.Cancel && e.CloseReason == CloseReason.UserClosing)
                Hide();
        }

        private async void EndRWindowsAndClose(RConsoleView[] views)
        {
            try
            {
                await System.Threading.Tasks.Task.WhenAll(views.Select(view => view.PrepareForApplicationExitAsync()));
            }
            catch (Exception ex) { EatException(ex); }
            finally
            {
                endingRWindows = false;
                if (!IsDisposed && IsHandleCreated)
                {
                    Enabled = true;
                    closeRetryQueued = true;
                    BeginInvoke(new Action(RetryClose));
                }
            }
        }

        private async void frmMain_FormClosing(object sender, FormClosingEventArgs e)
        {
            // WebView2 must return pending edits/export replies on the UI thread.
            // Await those children without blocking the native message pump.
            var webReports = new List<System.Threading.Tasks.Task<bool>>();
            foreach (Form child in MdiChildren)
                if (child is frmReportWebView web && web.PendingClose != null) webReports.Add(web.PendingClose);
                else if (child is frmScript script && script.PendingInteractiveClose != null) webReports.Add(script.PendingInteractiveClose);
            if (webReports.Count > 0 && !awaitingWebReportsClose)
            {
                e.Cancel = true;
                awaitingWebReportsClose = true;
                bool accepted = true;
                foreach (var pending in webReports) accepted &= await pending;
                // The other children have not been asked yet: Windows Forms stops asking the children at the first that cancels, and a
                // report always cancels its first asking to show its question.  The retry below asks each of them in turn, so a child
                // with unsaved changes must not veto the close here, where the user has had no chance to answer for it.
                awaitingWebReportsClose = false;
                if (accepted)
                {
                    // Also handle an already-completed preparation (for example
                    // an empty editor whose browser failed to initialise). The
                    // first close was cancelled by the child and still needs a
                    // retry; clear its pending marker to avoid repeating forever.
                    foreach (Form child in MdiChildren)
                        if (child is frmReportWebView web) web.CompleteParentClosePreparation();
                        else if (child is frmScript script) script.CompleteInteractiveParentClosePreparation();
                    closeRetryQueued = true;
                    BeginInvoke(new Action(RetryClose));
                }
                else
                {
                    foreach (Form child in MdiChildren)
                        if (child is frmReportWebView web) web.CancelParentClose();
                        else if (child is frmScript script) script.CancelInteractiveParentClose();
                        else (child as StatsDirectForm)?.NoteNonClosure();
                    CloseCancelled?.Invoke();
                }
                return;
            }
            if (awaitingWebReportsClose) { e.Cancel = true; return; }
            try
            {
                // Each child form will have been given the opportunity to save its data and close.
                InsideSubformClose = false;

                // If any have refused, they will not be safe to close - we should cancel the close if so.
                bool cancel = false;
                foreach (Form child in MdiChildren)
                {
                    if (child is StatsDirectForm && !((StatsDirectForm)child).SafeToClose)
                        cancel = true;
                }
                // The diagram editor is asked last, once every document is ready to close: its unsaved edits end with StatsDirect.
                if (!cancel && !DiagramEditsMayGo())
                    cancel = true;
                if (cancel)
                {
                    e.Cancel = true;
                    foreach (Form child in MdiChildren)
                        if (child is frmReportWebView web) web.CancelParentClose();
                        else if (child is frmScript script) script.CancelInteractiveParentClose();   // asked again at the next close, like the others
                        else (child as StatsDirectForm)?.NoteNonClosure();
                }
                else
                {
                    // Stop handling opens from other StatsDirect instances, as we're about to close.
                    IpcListener.StopListening();
                    SaveApplicationState();
                }
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Closing the main form failed due to an internal error", ex, false);
            }
        }

        // Apply the placement before the native window exists, including when a launch file opens an MDI child.
        internal void RestoreWindowPlacement()
        {
            var settings = Settings.Default;
            Rectangle bounds = new(settings.MainLeft, settings.MainTop, settings.MainWidth, settings.MainHeight);
            if (Screen.PrimaryScreen is Screen primary)
            {
                if (bounds.Width <= 0 || bounds.Height <= 0)
                {
                    // First launch: centre a window occupying three quarters of the primary screen.
                    bounds = primary.Bounds;
                    bounds.Inflate(-bounds.Width / 8, -bounds.Height / 8);
                }
                else if (!Settings.IsUsableWindowRectangle(bounds, Screen.AllScreens.Select(screen => screen.WorkingArea).ToArray()))
                    bounds = primary.WorkingArea;
            }
            if (bounds.Width > 0 && bounds.Height > 0)
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
            }
            WindowState = settings.MainWindowState == FormWindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
            windowStateBeforeMinimising = WindowState;
        }

        // The state the window was last shown in, normal or maximised, so that a window closed while minimised opens as it was
        private FormWindowState windowStateBeforeMinimising = FormWindowState.Normal;

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (FormWindowState.Minimized != WindowState)
                windowStateBeforeMinimising = WindowState;
        }

        /// <summary>
        /// Save any window state we need to our Settings object.
        /// </summary>
        private void SaveWindowState()
        {
            Settings.Default.NoteMainWindow(WindowState, Bounds, RestoreBounds, windowStateBeforeMinimising);
        }

        /// <summary>
        /// Save any window state we need to persistent storage.
        /// </summary>
        private void SaveApplicationState()
        {
            SaveWindowState();
            try { Settings.Default.Save(); }
            catch (Settings.UnavailableException) { /* Unreadable at startup, so the saved file is left as it was. */ }
        }

        private void frmMain_Load(object sender, EventArgs e)
        {
            FitWindowTabsToText();
            AddTemplates();
        }

        /// <summary>
        /// Makes the strip of window tabs tall enough for its text.  WinForms scales the form to the display's text size, but a TabControl's ItemSize is
        /// not part of that scaling, so the 25 pixel tab height from the designer stayed 25 pixels however large the text became: at 150% the captions lost
        /// their descenders and underscores, and at 200% and above most of each caption was cut off.  The toolbar below the tabs grows with the text as
        /// well, so the panel that holds them both is sized from what they need rather than from a scaled constant.
        /// </summary>
        private void FitWindowTabsToText()
        {
            //  What the designer's numbers were chosen for: Microsoft Sans Serif 8.25pt at 96 dpi
            const int designedTabHeight = 25;
            const int designedFontHeight = 13;

            int tabHeight = Math.Max(designedTabHeight, (int)Math.Ceiling(tabWindows.Font.Height * (double)designedTabHeight / designedFontHeight));
            Point padding = new(LogicalToDeviceUnits(12), LogicalToDeviceUnits(3));
            // Setting them again, although they are right, empties the row of tabs for a moment.
            if (tabWindows.Padding != padding || tabWindows.ItemSize.Height != tabHeight || tabWindows.Height != tabHeight)
            {
                tabWindows.Padding = padding;
                tabWindows.ItemSize = new Size(0, tabHeight);
                tabWindows.MaximumSize = Size.Empty;
                tabWindows.MinimumSize = new Size(0, tabHeight);
                tabWindows.MaximumSize = new Size(0, tabHeight);
                tabWindows.Height = tabHeight;
            }
            FitTabsPanel();
        }

        /// <summary>
        /// Fits the panel of the tabs, with the toolbar below them.  The tabs stay in view whatever the bar shows: a step that asks for data or for choices
        /// takes the toolbar's place only, so that the worksheet, the report and the other windows can still be reached while it waits.
        /// </summary>
        private void FitTabsPanel()
        {
            const int designedGapAboveTabs = 6;
            if (panelInView != currentPanelType)
            {
                ShowPanel(currentPanelType, false);
                return;
            }
            bool alone = currentPanelType == PanelType.Default;
            bool toolbar = toolbarShown && alone;
            int panelHeight = TopPanelHeight(LogicalToDeviceUnits(designedGapAboveTabs), tabWindows.Height, toolStrip.Height, toolbar);
            if (toolStrip.Visible == toolbar && pnlDefault.Height == panelHeight && (!alone || pnlTop.Height == panelHeight && pnlTop.MinimumSize.Height == panelHeight))
                return;
            bool unseen = HoldTopPanel();
            // Laid out once, with the toolbar and the height together: in steps, the tabs went to the bottom of the taller panel and back.
            pnlTop.SuspendLayout();
            pnlDefault.SuspendLayout();
            try
            {
                toolStrip.Visible = toolbar;
                pnlDefault.MaximumSize = Size.Empty;
                pnlDefault.MinimumSize = new Size(0, panelHeight);
                pnlDefault.MaximumSize = new Size(0, panelHeight);
                pnlDefault.Height = panelHeight;
                if (alone)   // the panel that holds it follows, as ShowPanel sets it when the default panel shows
                {
                    pnlTop.MinimumSize = new Size(0, panelHeight);   // the designer's minimum, 58 at 96 dpi, kept it at the toolbar's height once the toolbar was hidden
                    pnlTop.Height = panelHeight;
                }
            }
            finally
            {
                pnlTop.ResumeLayout(true);
                pnlDefault.ResumeLayout(true);
                ShowTopPanel(unseen);
            }
        }

        /// <summary>
        /// The panel above the documents, with the tabs, is painted once it has changed, and at once.  It was painted when all else was done, and until
        /// then the row of tabs stood empty.  It is not held back while the keyboard may have to go to another control in it, which could not take it then.
        /// </summary>
        private bool HoldTopPanel(bool tabsStayEnabled = true)
        {
            bool unseen = pnlTop.IsHandleCreated && (!pnlTop.ContainsFocus || tabsStayEnabled && tabWindows.Focused);
            if (unseen) DrawingControl.SuspendDrawing(pnlTop);
            return unseen;
        }

        private void ShowTopPanel(bool unseen)
        {
            if (unseen) DrawingControl.ResumeDrawing(pnlTop);
            else pnlTop.Update();
        }

        /// <summary>
        /// Whenever a document comes to the front, Windows Forms has the frame of this window drawn again for a menu of the older kind, which it does
        /// not have.  Windows then emptied the row of tabs, which stayed empty until the result had been written.
        /// </summary>
        protected override void OnMdiChildActivate(EventArgs e)
        {
            documentComingForward = true;
            try { base.OnMdiChildActivate(e); }
            finally { documentComingForward = false; }
        }
        private bool documentComingForward;

        protected override void WndProc(ref Message m)
        {
            const int WM_WINDOWPOSCHANGING = 0x46, SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOREDRAW = 8;
            if (documentComingForward && m.Msg == WM_WINDOWPOSCHANGING)
            {
                int flags = 2 * IntPtr.Size + 4 * sizeof(int);   // where WINDOWPOS holds them
                int value = Marshal.ReadInt32(m.LParam, flags);
                if ((value & (SWP_NOSIZE | SWP_NOMOVE)) == (SWP_NOSIZE | SWP_NOMOVE)) Marshal.WriteInt32(m.LParam, flags, value | SWP_NOREDRAW);
            }
            base.WndProc(ref m);
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool CanSelectMultipleRows
        {
            set => lblNonAdjoined.Visible = value;
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool CanSelectGroupMethod
        {
            set
            {
                lblGroupsBy.Visible = value;
                optGroupsByColumn.Visible = value;
                optGroupsByIdentifier.Visible = value;
            }
        }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool GroupsByIdentifier
        {
            set
            {
                optGroupsByColumn.Checked = !value;
                optGroupsByIdentifier.Checked = value;
            }
        }

        /// <summary>
        /// Shows the Input Menubar and waits for the user to select a range of data
        /// </summary>
        /// <param name="selectionMessage">The message to be shown to the user as what they're selecting</param>
        /// <param name="cancelButtonLabel">If null, the cancel button shows its standard message.  If non-null, the cancel button shows this.</param>
        /// <param name="wasPivoted">true if the user changed SelectGroupsByIdentifier, false if not</param>
        /// <returns>true if the user clicked OK, false if the user clicked Cancel</returns>
        public bool SelectCells(string selectionMessage, string cancelButtonLabel, out bool wasPivoted)
        {
            bool status;
            bool oldSelectGroupsByIdentifier = SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier;
            using (new DefaultCursor())
            {
                lblSelectionMessage.Text = selectionMessage;
                lblOkOrRightMouse.Visible = true;
                ShowPanel(PanelType.Selection, false);
                string oldCancelText = cmdCancel.Text;
                if (null != cancelButtonLabel)
                    cmdCancel.Text = cancelButtonLabel;
                selectingData = true;
                okPressed = false;
                cancelPressed = false;
                // wait here until user presses OK or Cancel, or does something else suitable
                do
                {
                    Application.DoEvents(); // HACK: Force an inner event loop
                    PageMenus.ReviewWhileWaiting();
                    Thread.Sleep(5);
                } while (selectingData);
                if (null != puntedException)
                {
                    Exception ex = puntedException;
                    puntedException = null;
                    throw ex;
                }
                if (okPressed)
                {
                    status = true;
                    wasPivoted = false;
                }
                else
                {
                    status = false;
                    wasPivoted = oldSelectGroupsByIdentifier != SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier;
                }
                if (!wasPivoted)
                    LeaveSelectionBar();
                cmdCancel.Text = oldCancelText;
                // Wait for the screen to update
            }
            return status;
        }

        /// <summary>
        /// Ends a question for cells.  Its bar stays until something else takes its place, which is often the next question or the result.  The toolbar
        /// came back in between until 5.4.28, so that the worksheet moved up and down again, and all of it was drawn anew, with every selection.
        /// </summary>
        private void LeaveSelectionBar()
        {
            currentPanelType = PanelType.Default;
            PutAwaySoon();
        }

        private void PutAwaySoon()
        {
            if (IsHandleCreated) BeginInvoke(PutAwayAnsweredBar);
            else PutAwayAnsweredBar();
        }

        /// <summary>Nothing has taken the place of a bar whose question has been answered, so it goes.</summary>
        private void PutAwayAnsweredBar()
        {
            if (panelInView != currentPanelType && !answeredBarStays && !IsDisposed) ShowPanel(currentPanelType, false);
        }

        /// <summary>Shows a message in a window of its own.  The bar stays behind it: the question is often asked again after the message.</summary>
        internal DialogResult ShowMessageBox(Func<DialogResult> show)
        {
            answeredBarStays = true;
            try { return show(); }
            finally
            {
                answeredBarStays = false;
                PutAwaySoon();
            }
        }

        /// <summary>The last question has its answer.  The bar says what goes on until the result is there.</summary>
        internal void ShowThatQuestionsAreAnswered()
        {
            if (panelInView != PanelType.Selection || currentPanelType == PanelType.Selection) return;
            lblSelectionMessage.Text = "Calculating...";
            lblOkOrRightMouse.Visible = false;
            CanSelectMultipleRows = false;
            CanSelectGroupMethod = false;
            pnlSelection.Update();
            lblSelectionMessage.Update();
        }

        /// <summary>Does something once the bar that asks for cells goes out of view, or at once when it is not in view.</summary>
        internal void WhenSelectionBarGoes(Action action)
        {
            if (panelInView == PanelType.Selection) selectionBarGoes += action;
            else action();
        }

        private void cmdOK_Click(object sender, EventArgs e)
        {
            NoteEndOfSelection(true);
        }

        /// <summary>
        /// Stops any pending selection or input of data.
        /// </summary>
        /// <param name="ok"></param>
        public void NoteEndOfSelection(bool ok)
        {
            okPressed = ok;
            selectingData = false;
            inputtingData = false;
        }

        public bool IsSelecting => selectingData;

        public bool IsInputtingData => inputtingData;

        private void cmdCancel_Click(object sender, EventArgs e)
        {
            try
            {
                bool wasInputting = inputtingData;
                NoteEndOfSelection(false);
                if (wasInputting)
                {
                    IEnumerable<Parameter> parametersBeingCollected = GetAllOutstandingParameters();
                    MaybeCloseOperationOnCancel(parametersBeingCollected);
                }
            }
            catch (Exception ex)
            {
                PuntThroughEventLoop(ex);
            }
        }

        /// <summary>
        /// A user has just cancelled a running operation.
        /// Under some circumstances, this returns them to the menu of operations they can do.
        /// Under other circumstances, this closes the operation completely.
        /// Depending on which, we either throw a CloseCurrentOperationException (which closes the operation completely) or merely return, which allows the menu of follow-on operations to be shown if required.
        /// </summary>
        private static void MaybeCloseOperationOnCancel(IEnumerable<Parameter> parametersBeingCollected)
        {
            if (ShouldCloseOperationOnCancel(parametersBeingCollected))
                throw new CloseCurrentOperationException();
        }

        /// <summary>
        /// Returns true iff the current operation is one that should close the entire set of operations if it is cancelled while it's processing.
        /// </summary>
        /// <returns></returns>
        private static bool ShouldCloseOperationOnCancel(IEnumerable<Parameter> parametersBeingCollected)
        {
            // #573: Always close operations on cancel.
            /*
            // If the operation is unknown, back out of it as soon as possible.  This case should never occur in theory.
            if (null == mostRecentOperation)
                return true;

            // Operations that are follow-ons should not close completely unless they are the only follow-on; they should offer the choice of doing other follow-ons.
            if (mostRecentOperation.HasPrerequisites)
            {
                // Which prereq was run?  If we can't find one, assume close completely.
                if (null == knownParameters)
                    return true;
                if (!knownParameters.ContainsKey(OPERATION_MEMORY_NAME))
                    return true;
                IList<string> previousOperations = knownParameters[OPERATION_MEMORY_NAME].AsStringList;
                foreach (string prereqName in mostRecentOperation.PrerequisiteOperationNames)
                {
                    if (previousOperations.Contains(prereqName))
                    {
                        // Found the operation - see what it has
                        Operation previousOperation = TemplateFactory.Operations[prereqName];
                        // Does the prereq allow other follow-ons?  If so, keep open; if not, close.
                        return previousOperation.AvailableSuggestedOperations(new TemplateProcessor(SDApplication.SoleInstance), knownParameters).Count <= 1;
                    }
                }

                // If we get here, no operation matched.  Don't know how we got here; close.
                return false;
            }

            // If we get here, it's not a follow-on
             */

            bool atLeastOneCancel = false;
            bool atLeastOneNonCancel = false;
            foreach (Parameter parameter in parametersBeingCollected)
            {
                atLeastOneCancel |= null != parameter.CancelSkipsParameter;
                atLeastOneNonCancel |= null == parameter.CancelSkipsParameter;
            }
            // If all the parameters we're gathering are skipped if a cancel happens, skip - and don't close the operation
            if (atLeastOneCancel && !atLeastOneNonCancel)
                return false;

            // Otherwise, operations that are not follow-ons should always close completely
            return true;
        }

        /// <summary>
        /// Returns true iff the current operation is one that should close the entire set of operations if it is cancelled while it's processing.
        /// </summary>
        /// <returns></returns>
        private bool ShouldShowClose()
        {
            // If the operation is unknown, back out of it as soon as possible.  This case should never occur in theory.
            if (null == mostRecentOperation)
                return true;

            // Operations that are follow-ons should not close completely unless they are the only follow-on; they should offer the choice of doing other follow-ons.
            if (mostRecentOperation.HasPrerequisites)
            {
                // Which prereq was run?  If we can't find one, assume close completely.
                if (null == knownParameters)
                    return true;
                if (!knownParameters.ContainsKey(OPERATION_MEMORY_NAME))
                    return true;
                return false;
            }

            // Otherwise, operations that are not follow-ons should always close completely
            return true;
        }

        private IEnumerable<Parameter> GetAllOutstandingParameters()
        {
            List<Parameter> parameters = new();
            TableLayoutPanel tlp = GetUserInputTable();
            if (null != tlp)
            {
                foreach (Control column in tlp.Controls)
                {
                    foreach (Control control in column.Controls)
                    {
                        if (null != control.Tag)
                        {
                            Parameter parameter = (Parameter)control.Tag;
                            if (!parameters.Contains(parameter))
                                parameters.Add(parameter);
                        }
                    }
                }
            }
            return parameters;
        }

        private void openToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                OpenFile();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Open failed due to an internal error", ex, false);
            }
        }

        internal bool OpenFile()
        {
            // Unknown path, prompt for path to which to save
            openFileDialog.Title = "Open file";
            DialogResult result = openFileDialog.ShowDialog(this);
            if (DialogResult.Cancel == result)
            {
                // User cancelled, failed open
                return false;
            }
            return OpenFile(openFileDialog.FileName, false);
        }

        internal bool OpenFile(string path, bool removeFromRecentFilesIfNotFound)
        {
            using (new WaitCursor())
            {
                string fileName = Path.GetFileName(path);
                bool isTempFile = null != fileName && fileName.StartsWith("~");
                // User wants to open the file - but which file type?
                string extension = Path.GetExtension(path);
                extension = extension?.ToLower(CultureInfo.InvariantCulture);
                if (extension == ".ipynb")
                {
                    PendingNotebookOpen = OpenNotebookSafelyAsync(path);
                    return true;
                }
                if (SpreadsheetFiles.CanOpen(extension) || RDataFiles.IsRData(extension))
                {
                    return CreateGrid(path, isTempFile, null) != null;
                }
                if (extension is ".mht" or ".mhtml" or ".docx")
                {
                    SdApplication.SoleInstance.MsgboxX("This report format is no longer edited in StatsDirect. Open it in Word or another compatible editor and save it as HTML, then open the HTML file here. The original file has not been changed.", MessageBoxButtons.OK, MessageBoxIcon.Information, "Open legacy report", true);
                    return false;
                }
                if (extension is ".htm" or ".html" or ".txt" or ".rtf")
                {
                    CreateReport(path, isTempFile);
                    return true;
                }
                if (extension is ".cs" or ".vb" or ".r")
                    return CreateScriptWindow(path, isTempFile) != null;
                if (extension == StatsDirect.R.Interactive.RSessionFile.Extension)
                    return OpenRSession(path);
                if (extension == ".json")
                    return OpenDiagram(path);
                if (".sdw".Equals(extension))
                {
                    return OpenSdwOrPrompt(path);
                }
                SdApplication.SoleInstance.MsgboxX("Could not open '" + path + "'.  StatsDirect can open Excel workbooks, HTML reports, plain text and script files.", MessageBoxButtons.OK, MessageBoxIcon.Error, "StatsDirect", true);
                SdApplication.SoleInstance.NoteRecentFile(path, false);
                return false;
            }
        }

        private bool OpenSdwOrPrompt(string path)
        {
            while (true)
            {
                bool sd2ExistsAndSupportsConversion = FindStatsDirect2(out string sd2Path);
                if (sd2ExistsAndSupportsConversion)
                    return ConvertSdwAndOpen(path, sd2Path);

                // If we get here, SD2 exists but does not support conversion (path not null) or does not exist at all (path null)
                bool tryToOpen = PromptUserToInstallOrUpgradeSd2(null != sd2Path);
                if (!tryToOpen)
                    return false;
            }
        }

        private bool ConvertSdwAndOpen(string sdwPath, string sd2Path)
        {
            // StatsDirect 2 always writes beside its input. Never probe or delete a
            // ~fromsd2.xls file in the user's folder, even on a failed launch.
            using var conversion = new LegacyConversion();
            string copy = Path.Combine(conversion.Folder, "source.sdw");
            string converted = Path.Combine(conversion.Folder, "source~fromsd2.xls");
            File.Copy(sdwPath, copy);
            try { conversion.Run(sd2Path, "/FileConvert", copy); }
            catch (OperationCanceledException) { return false; }
            if (!File.Exists(converted)) throw new IOException("The converter did not produce a workbook.");
            return CreateGrid(converted, true, Path.GetFileNameWithoutExtension(sdwPath)) != null;
        }

        private bool PromptUserToInstallOrUpgradeSd2(bool isUpgrade)
        {
            using frmInstallStatsDirect2 f = new(isUpgrade);
            f.ShowDialog(this);
            return f.UserThinksStatsDirect2IsInstalled;
        }

        private static bool FindStatsDirect2(out string sd2Path)
        {
            string programFilesFolder = Environment.GetFolderPath(Environment.Is64BitOperatingSystem ? Environment.SpecialFolder.ProgramFilesX86 : Environment.SpecialFolder.ProgramFiles);
            string statsDirectFolder = Path.Combine(programFilesFolder, "StatsDirect");
            if (!Directory.Exists(statsDirectFolder))
            {
                sd2Path = null;
                return false;
            }
            string sd2ExePath = Path.Combine(statsDirectFolder, "StatsDirect.exe");
            if (!File.Exists(sd2ExePath))
            {
                sd2Path = null;
                return false;
            }
            // If we get here, there's something claiming to be StatsDirect.exe
            sd2Path = sd2ExePath;
            FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(sd2ExePath);
            // 2.8.0 was the earliest version with the open functionality.  It's only available in StatsDirect 2.
            return versionInfo.ProductMajorPart == 2 && versionInfo.ProductMinorPart >= 8;
        }

        private void newScriptToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                ((frmScript)CreateScriptWindow()).ShowR(string.Empty, "R session", runImmediately: false);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Creating an R session failed due to an internal error", ex, false);
            }
        }

        private void cmdClose_Click(object sender, EventArgs e)
        {
            try
            {
                // The Close button is sometimes visible in place of the Cancel button.  Deal with this!
                if (selectingData || inputtingData)
                {
                    cancelPressed = true;
                    bool wasInputting = inputtingData;
                    IEnumerable<Parameter> parametersBeingCollected = GetAllOutstandingParameters();
                    CancelCurrentOperation();

                    if (wasInputting)
                        MaybeCloseOperationOnCancel(parametersBeingCollected);
                }
                else
                {
                    // If we get here, the Close button closes the operation.
                    // Nuke the cache of starting parameters, so that they are not used by mistake in later tests.
                    knownParameters = null;
                    pnlFollowOnInstructions.Visible = false;
                    ShowPanel(PanelType.Default, false);
                }
            }
            catch (Exception ex)
            {
                PuntThroughEventLoop(ex);
            }
        }

        /// <summary>
        /// An unpleasant hack.  In debug mode, CLR exceptions propagate up the stack through sections of native code.
        /// In release code, they don't, hence this mechanism to avoid Windows exceptions being triggered.
        /// </summary>
        /// <param name="ex"></param>
        internal void PuntThroughEventLoop(Exception ex)
        {
            puntedException = ex;
            selectingData = false;
            inputtingData = false;
        }

        /// <summary>
        /// Ensure the specified panel is shown.
        /// </summary>
        /// <param name="panelType"></param>
        /// <param name="enforceHeightOnOperations"></param>
        /// <remarks>Even if the panel is already shown, this re-shows; this is because the panel sometimes requires resizing.</remarks>
        private void ShowPanel(PanelType panelType, bool enforceHeightOnOperations)
        {
            // While a calculation runs it can only be cancelled, and a message is to be answered first.
            bool tabsEnabled = panelType is not (PanelType.Progress or PanelType.ModalMessage);
            // For the next question for cells only the words in the bar change.
            bool sameBar = panelType == PanelType.Selection && panelInView == PanelType.Selection;
            bool unseen = !sameBar && HoldTopPanel(tabsEnabled);
            try
            {
                pnlTop.SuspendLayout();
                currentPanelType = panelInView = panelType;
                pnlOperations.Visible = PanelType.Operations == panelType;
                pnlSelection.Visible = PanelType.Selection == panelType;
                pnlProgress.Visible = PanelType.Progress == panelType;
                pnlModalMessage.Visible = PanelType.ModalMessage == panelType;
                tabWindows.Enabled = tabsEnabled;
                FitTabsPanel();
                // A panel brought to the front is laid out last, so below the tabs.
                switch (panelType)
                {
                    case PanelType.Default:
                        break;
                    case PanelType.ModalMessage:
                        pnlModalMessage.BringToFront();
                        pnlTop.Height = pnlDefault.Height + Math.Max(pnlModalMessage.PreferredSize.Height, 58);
                        break;
                    case PanelType.Operations:
                        pnlOperations.BringToFront();
                        ResizeContainer(enforceHeightOnOperations);
                        break;
                    case PanelType.Progress:
                        pnlProgress.BringToFront();
                        pnlTop.Height = pnlDefault.Height + pnlProgress.Height;
                        break;
                    case PanelType.Selection:
                        pnlSelection.BringToFront();
                        pnlTop.Height = pnlDefault.Height + pnlSelection.Height;
                        break;
                    default:
                        throw new ArgumentOutOfRangeException(nameof(panelType), panelType, "Unknown panel type to be shown");
                }
            }
            finally
            {
                pnlTop.ResumeLayout(false);
                pnlTop.PerformLayout();
                ShowTopPanel(unseen);
            }
            if (panelInView == PanelType.Selection) return;
            Action gone = selectionBarGoes;
            selectionBarGoes = null;
            gone?.Invoke();
        }

        private void ResizeContainer(bool enforceHeightOnOperations)
        {
            int tableHeight = 0;
            if (HasUserInputTable())
            {
                TableLayoutPanel tlp = GetUserInputTable();
                tableHeight = tlp.PreferredSize.Height + tlp.Margin.Top;
                tlp.Width = pnlUser.Width;
            }
            // The operations panel is always at least the same height as the standard panel (58 pixels), but must also fit both left-hand and right-hand content
            int leftHandHeight = tlpSelectOperation.Height;
            int contentHeight = Math.Max(tableHeight, leftHandHeight);
            contentHeight = Math.Max(contentHeight, 58);

            // Set a constraint on the maximum height of the table so that it's never off the bottom of the window
            int constrainedHeight = Math.Min(contentHeight, Height - HEIGHT_BREATHING_SPACE - pnlDefault.Height);
            // A bar shorter than its content clips it: the Further analysis row suggested after a run was laid out below the visible edge
            // once the bar had shrunk to the default panel, which is short while a report is in front.  The heights are set whenever they
            // are too small, and otherwise only when the caller enforces them, which also lets them shrink.
            if (enforceHeightOnOperations || pnlTop.Height < pnlDefault.Height + constrainedHeight)
            {
                pnlTop.Height = pnlDefault.Height + constrainedHeight;
                pnlOperations.Height = constrainedHeight;
                tlpOperations.Height = contentHeight;
                pnlUser.Height = contentHeight;
            }

            bool shouldScrollVertically = constrainedHeight < contentHeight;
            tlpOperations.AutoScroll = shouldScrollVertically;
            // The following is a workaround for the TableLayoutPanel apparently not following its own wishes for height, even when the preferred height is reported correctly.  No idea why!
            if (HasUserInputTable())
            {
                TableLayoutPanel tlp = GetUserInputTable();
                tlp.Height = contentHeight;
            }
        }

        internal bool IsCalculateButton(Control control)
        {
            return control == cmdCalculate;
        }

        private bool HasUserInputTable()
        {
            return pnlUser.Controls.ContainsKey(USER_INPUT_TABLE_NAME);
        }

        private void PushPanel(PanelType panelType, bool enforceHeightOnOperations)
        {
            panelTypeStack.Push(currentPanelType);
            ShowPanel(panelType, enforceHeightOnOperations);
        }

        private void PopPanel(bool enforceHeightOnOperations)
        {
            /** Removed functionality for now - we'll put up with the slight flicker on close in exchange for not having to work out all the ways this might go wrong!
            if (InsideSubformClose)
            {
                pendingPanelPops++;
                return;
            }
             **/
            PanelType pt = PanelType.Default;
            if (panelTypeStack.Count > 0)
                pt = panelTypeStack.Pop();
            ShowPanel(pt, enforceHeightOnOperations);
        }

        /// <summary>
        /// Ensure the relevant operation is performed
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cmdCalculate_Click(object sender, EventArgs e)
        {
#if !WATCH_EXCEPTIONS
            try
            {
#endif
                // The Calculate button is sometimes visible in place of the OK button.  Deal with this!
                if (selectingData || inputtingData)
                {
                    selectingData = false;
                    inputtingData = false;
                    okPressed = true;
                    return;
                }
                DoCalculate();
#if !WATCH_EXCEPTIONS
            }
            catch (Exception ex)
            {
                PuntThroughEventLoop(ex);
            }
#endif
        }

        internal void DoCalculate()
        {
            try
            {
                DoCalculateInternal();
            }
            catch (CancelCurrentOperationAndDoException)
            {
                // If this is thrown, there must be an exception handler further up the stack capable of catching it - make sure we don't get in the way.
                throw;
            }
#if !WATCH_EXCEPTIONS
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Error while running operation", ex, false);
            }
#endif
        }

        private void DoCalculateInternal()
        {
            SDListItem selectedItem = (SDListItem)cboOperation.SelectedItem;
            Operation operation = TemplateFactory.Operations[selectedItem.Operation];
            DoOperationOnceOrUntilCancelled(operation, knownParameters);
        }

        /// <summary>
        /// Return true on success, false on failure such as a user close.
        /// </summary>
        /// <param name="operation"></param>
        /// <param name="inputParameters"></param>
        /// <returns></returns>
        internal bool DoOperationOnceOrUntilCancelled(Operation operation, ParameterBag inputParameters)
        {
            Operation currentOperation = DoOperation(operation, inputParameters, false);
            // If we're in batch mode and an operation failed or was cancelled, return indicating failure.  This should cause the calling loop to quit.
            if (null == currentOperation && chkBatchMode.Checked)
                return false;
            // Re-run the same operation if it's a repeated one (such as an instant function)
            while (null != currentOperation && currentOperation.SuggestsSelf)
            {
                currentOperation = DoOperation(currentOperation, knownParameters, false);
                // If we're in batch mode and an operation failed or was cancelled, return indicating failure.  This should cause the calling loop to quit.
                if (null == currentOperation && chkBatchMode.Checked)
                    return false;
            }
            // If we get here, the operation may or may not have succeeded.
            return null != currentOperation;
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="operation"></param>
        /// <param name="inputParameters"></param>
        /// <param name="isRedo"></param>
        /// <returns>The operation most recently run to completion (as it can change), or null if the most recent operation was cancelled or otherwise didn't complete</returns>
        internal Operation DoOperation(Operation operation, ParameterBag inputParameters, bool isRedo)
        {
            if (LearningCalculationRunning)
            {
                SdApplication.SoleInstance.MsgboxX("Finish or stop the learning assistant's calculation before starting another analysis.", MessageBoxButtons.OK, MessageBoxIcon.Information, "Analysis in progress", true);
                return null;
            }
            // If we're already running an operation, another DoOperation further up the stack has control.  Punt this operation to it!
            if (InOperation)
                throw new CancelCurrentOperationAndDoException(operation, inputParameters);

            // If we get here, we're the topmost DoOperation on the stack.  We have responsibility for processing the current operation plus anything that might interrupt it.
            while (true)
            {
                try
                {
                    Text = "StatsDirect: " + operation;
                    // AI Assist is told of an analysis that has run from inside this call (AnalysisCompleted).
                    return DoOperationInternal(operation, inputParameters, isRedo);
                }
                catch (InvalidDataException ex)
                {
                    string errorMessage = ex.Message;
                    SdApplication.SoleInstance.MsgboxX(errorMessage, MessageBoxButtons.OK, MessageBoxIcon.Error, "StatsDirect", true);
                    // Treat this as a restart of the operation, without keeping any data - we don't know which data is bad, and if we keep it we risk getting stuck in a loop
                    /*
                    // That one failed due to invalid data - keep the same data and try it again, which should prompt the user to fix it!
                    inputParameters = ex.InputParameters;
                     */
                }
                catch (CancelCurrentOperationAndDoException ex)
                {
                    CancelCurrentOperation();
                    ShowPanel(PanelType.Default, false); // As if starting from a new operation
                    operation = ex.Operation;
                    inputParameters = ex.InputParameters;
                    // Go round again, processing this operation
                }
                catch (SelectedOperationChangedException ex)
                {
                    if (isRedo)
                    {
                        // We don't want to risk going round again; there's a good chance of an infinite loop.  Close instead.
                        CloseCurrentOperation();
                        return null;
                    }
                    else
                    {
                        CancelCurrentOperation();
                        SDListItem selectedItem = (SDListItem)cboOperation.SelectedItem;
                        operation = TemplateFactory.Operations[selectedItem.Operation];
                        // Keep existing input parameters.  TODO: Is this correct, or should we be going back to the originals?
                        inputParameters = ex.InputParameters;
                        // Go round again, processing this operation
                    }
                }
                catch (CloseCurrentOperationException)
                {
                    CloseCurrentOperation();
                    // The operation did not run to completion
                    return null;
                }
                finally
                {
                    // Leave help as is if there are follow-on functions, fixes #18
                    if (operation.SuggestedOperations.Count == 0)
                    {
                        ResetHelp();
                    }
                    Text = "StatsDirect";
                }
            }
        }

        /// <summary>
        /// The Help topic of an operation.  A follow-on that names none is explained on the page of the analysis that it follows, which is the latest of
        /// the operations that have run with its parameters to suggest it.  The topic is cleared after each follow-on, so the second one after an
        /// analysis can't rely on finding the analysis's topic still set.
        /// </summary>
        /// <returns>Null if there is no topic to be found, and the topic is then left as it is.</returns>
        internal static HelpContext HelpFor(Operation operation, ParameterBag inputParameters)
        {
            if (null != operation.HelpContext || null == inputParameters || !inputParameters.ContainsKey(OPERATION_MEMORY_NAME))
                return operation.HelpContext;
            List<Operation> explained = inputParameters[OPERATION_MEMORY_NAME].AsStringList
                .Select(name => TemplateFactory.Operations.TryGetValue(name, out Operation earlier) ? earlier : null)
                .Where(earlier => null != earlier?.HelpContext)
                .Reverse()
                .ToList();
            return (explained.Find(earlier => earlier.SuggestedOperations.Any(suggested => suggested.Name == operation.Name)) ?? explained.FirstOrDefault())?.HelpContext;
        }

        private static void ResetHelp()
        {
            SdApplication.SoleInstance.ActiveHelpUrl = null;
            SdApplication.SoleInstance.ActiveHelpTopic = 0; // ToC
        }

        private void CloseCurrentOperation()
        {
            CancelCurrentOperation();
            pnlFollowOnInstructions.Visible = false;
            ShowPanel(PanelType.Default, false);
        }

        private void CancelCurrentOperation()
        {
            // We may have been selecting or inputting data.  If we were, ensure we're not now.
            if (selectingData || inputtingData)
            {
                selectingData = false;
                inputtingData = false;
                okPressed = false;
                cancelProgressPressed = false;
                // No other state needs fixing.
            }
            // We may have had one or more parameters displayed
            ClearCombinedParameters();
            SdApplication.SoleInstance.EraseAnyOutstandingParameters();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="operation"></param>
        /// <param name="inputParameters"></param>
        /// <param name="isRedo"></param>
        /// <returns>The most recently run operation if it ran to completion, null otherwise</returns>
        /// <remarks>This is decorated with HandlesChangedOperationAttribute to mark that its *caller* will catch that.  DO NOT allow this to be called by anything that doesn't catch SelectedOperationChangedException and CancelCurrentOperationAndDoException!
        /// Similarly, it's decorated in such a way that the compiler won't inline it, even though the method is only called in one place.  This ensures the attribute is preserved for the stack walk we do in InOperation.</remarks>
        [CallerHandlesChangedOperation]
        [MethodImpl(MethodImplOptions.NoInlining)]
        private Operation DoOperationInternal(Operation operation, ParameterBag inputParameters, bool isRedo)
        {
            using (new WaitCursor())
            {
                mostRecentOperation = operation;

                // Set help
                HelpContext help = HelpFor(operation, inputParameters);
                if (null != help)
                {
                    SdApplication.SoleInstance.ActiveHelpTopic = help.ChmId;
                    if (null != help.Url)
                        SdApplication.SoleInstance.ActiveHelpUrl = help.Url;
                }

                // Self-referential operations are assumed to be instant and repeatable, so are set up immediately in the interface.  Others are run normally, and only then do they get any follow-on operations.
                ITemplateProcessor templateProcessor = new TemplateProcessor(SdApplication.SoleInstance);
                StepOutput outputParameters;
                SuggestFromOperation(operation, inputParameters, SuggestionTime.BeforeOperation);
                if (operation.SuggestsSelf)
                {
                    if (null == inputParameters)
                        inputParameters = new ParameterBag();
                    outputParameters = SetInterfaceAndTryToRun(templateProcessor, operation, inputParameters);
                }
                else
                {
                    outputParameters = templateProcessor.Execute(operation, inputParameters); // Keep the results of this; some functions (notably the best subset of multiple linear regression) relies on replacing parameters
                    // Null output parameters indicate a cancelled operation
                    if (null != outputParameters)
                        NoteOperation(outputParameters, operation);
                }

                ParameterBag endingParameters;
                if (null == outputParameters)
                {
                    // User cancelled - keep the starting parameters for when they run again
                    endingParameters = inputParameters;
                }
                else
                {
                    endingParameters = new ParameterBag();
                    foreach (KeyValuePair<string, FilledParameter> pair in outputParameters.ParameterBag.Pairs)
                    {
                        if (pair.Value.IsInputParameter)
                            endingParameters.Add(pair);
                    }
                }
                knownParameters = endingParameters;

                if (null != outputParameters)
                {
                    // AI Assist follows an analysis it opened: once it has run, its conversation says where the results are.
                    // It is told here, before any further analysis is suggested. The first of those (multiple comparisons
                    // after an analysis of variance) opens at once in this analysis's place, and leaving it ends the whole
                    // operation without a completed analysis: told only afterwards, the conversation would go on saying
                    // that the setup is open, and would make no offer to interpret the results.
                    AnalysisCompleted?.Invoke(operation);
                    // If the operation succeeded and there are any follow-up operations, suggest them to the user now.
                    SuggestFromOperation(operation, endingParameters, SuggestionTime.AfterOperation);
                }

                return null == outputParameters ? null : operation;
            }
        }

        /// <summary>
        /// The specified operation caused the results to be generated.  Note it in the list of operations that are kept with the results.
        /// </summary>
        /// <param name="results"></param>
        /// <param name="operation"></param>
        private static void NoteOperation(StepOutput results, Operation operation)
        {
            if (null == results)
                return;

            // TODO: Do we need to clone the list (or, more likely, the FilledParameter and the list) so that operations that are cancelled don't pollute the list of operations that succeed?
            if (!results.ParameterBag.ContainsKey(OPERATION_MEMORY_NAME))
                results.ParameterBag.AddInput(OPERATION_MEMORY_NAME, new List<string>());
            IList<string> operations = results.ParameterBag[OPERATION_MEMORY_NAME].AsStringList;
            string operationName = operation.Name;
            if (!operations.Contains(operationName))
                operations.Add(operationName);
        }

        internal void SuggestFromOperation(Operation operation, ParameterBag inputParameters, SuggestionTime suggestionTime)
        {
            // If there are any follow-up operations, suggest them to the user now.
            // Follow-up operations are found in this order:
            // 1. If the current operation defines any, use only them.
            // 2. If a previous operation that has run with this set of parameters defines any, use the operations on the earliest such operation that ran.
            // 3. Otherwise, there are no follow-up operations.
            Operation suggestingOperation = operation;
            bool hasSuggestedOperations = suggestingOperation.AvailableSuggestedOperations(new TemplateProcessor(SdApplication.SoleInstance), inputParameters).Count > 0;
            if (!hasSuggestedOperations)
            {
                if (null != inputParameters)
                {
                    if (inputParameters.ContainsKey(OPERATION_MEMORY_NAME))
                    {
                        foreach (string operationName in inputParameters[OPERATION_MEMORY_NAME].AsStringList)
                        {
                            if (TemplateFactory.Operations.ContainsKey(operationName))
                            {
                                suggestingOperation = TemplateFactory.Operations[operationName];
                                hasSuggestedOperations = suggestingOperation.AvailableSuggestedOperations(new TemplateProcessor(SdApplication.SoleInstance), inputParameters).Count > 0;
                                if (hasSuggestedOperations)
                                    break;
                            }
                        }
                    }
                }
            }
            IList<SuggestedOperation> availableSuggestedOperations = suggestingOperation.AvailableSuggestedOperations(new TemplateProcessor(SdApplication.SoleInstance), inputParameters);
            bool suggestsOthers = availableSuggestedOperations.Count > 1
                || availableSuggestedOperations.Count == 1 && TemplateFactory.Operations.ContainsKey(availableSuggestedOperations[0].Name) && suggestingOperation != TemplateFactory.Operations[availableSuggestedOperations[0].Name];
            bool onlySuggestsFollowOns = !operation.SuggestsSelf && suggestingOperation == operation;

            if (SuggestionTime.BeforeOperation == suggestionTime)
            {
                pnlSelectOperation.Visible = hasSuggestedOperations && suggestsOthers && (operation.SuggestsSelf || !onlySuggestsFollowOns);
            }
            else
            {
                pnlSelectOperation.Visible = hasSuggestedOperations && suggestsOthers;
            }
            if (hasSuggestedOperations)
            {
                IList<SDListItem> suggestedListItems = new List<SDListItem>();
                foreach (SuggestedOperation su in availableSuggestedOperations)
                {
                    Operation suggestedOperation = TemplateFactory.Operations[su.Name];
                    string name = suggestedOperation.FriendlyName ?? suggestedOperation.Name;
                    suggestedListItems.Add(new SDListItem(name, su.Name));
                }
                ParameterBag strippedParameters = null == inputParameters ? new ParameterBag() : inputParameters.CopyWithoutOutputParameters();
                SuggestOperations(suggestedListItems, strippedParameters, operation, suggestionTime);
            }
        }

        internal void SuggestOperations(IList<SDListItem> suggestedListItems, ParameterBag inputParameters, Operation currentOperation, SuggestionTime suggestionTime)
        {
            // If it's the same list of operations, don't change the list!
            bool shouldRegenerateList = suggestedListItems.Count != cboOperation.Items.Count;
            if (!shouldRegenerateList)
            {
                // Same number of items - are they the same operations?
                for (int i = 0; i < suggestedListItems.Count; i++)
                {
                    if (!((SDListItem)cboOperation.Items[i]).Operation.Equals(suggestedListItems[i].Operation))
                    {
                        shouldRegenerateList = true;
                        break;
                    }
                }
            }

            try
            {
                int selectedItemNumber = 0;
                settingUpSubOperations = true;
                if (shouldRegenerateList)
                {
                    cboOperation.Items.Clear();
                    int itemNumber = 0;
                    foreach (SDListItem suggestedListItem in suggestedListItems)
                    {
                        cboOperation.Items.Add(suggestedListItem);
                        if (currentOperation.Name.Equals(suggestedListItem.Operation))
                        {
                            selectedItemNumber = itemNumber;
                        }
                        itemNumber++;
                    }
                    // As wide as the longest name in the font of this screen, with room for the arrow.  A fixed number of pixels for each letter
                    // cut the names off where Windows enlarges the text.
                    cboOperation.Width = cboOperation.MaximumItemWidth() + SystemInformation.GetVerticalScrollBarWidthForDpi(cboOperation.DeviceDpi);
                    cboOperation.DropDownWidth = cboOperation.Width;
                }
                else
                {
                    int itemNumber = 0;
                    foreach (object oSuggestedOperation in cboOperation.Items)
                    {
                        SDListItem suggestedListItem = (SDListItem)oSuggestedOperation;
                        if (currentOperation.Name.Equals(suggestedListItem.Operation))
                        {
                            selectedItemNumber = itemNumber;
                            break;
                        }
                        itemNumber++;
                    }
                }
                if (cboOperation.Items.Count > 0)
                {
                    // cboOperation.Enabled = cboOperation.Items.Count > 1; Removed in #699
                    ShowPanel(PanelType.Operations, false);
                    knownParameters = inputParameters;
                    // ReSharper disable RedundantCheckBeforeAssignment
                    // Test before assignment, in case the combo throws events when assigning the same value
                    if (cboOperation.SelectedIndex != selectedItemNumber)
                    // ReSharper restore RedundantCheckBeforeAssignment
                    {
                        cboOperation.SelectedIndex = selectedItemNumber;
                    }
                    if (SuggestionTime.AfterOperation == suggestionTime)
                    {
                        SDListItem selectedItem = (SDListItem)cboOperation.SelectedItem;
                        Operation operation = TemplateFactory.Operations[selectedItem.Operation];
                        MaybeRunSelectedOperation(operation);
                    }
                }
            }
            finally
            {
                settingUpSubOperations = false;
            }
        }

        private static bool ShouldRunOperationOnSelection(Operation operation, ParameterBag inputParameters)
        {
            // If the operation has some initial parameters that can be batched, we should start it and let it populate those parameters
            if (operation.Steps.Count > 0)
            {
                Step firstStep = operation.Steps[0];
                if (firstStep is ParametersStep pStep)
                {
                    foreach (Parameter p in pStep.Parameters)
                    {
                        if (p.MustRequest || null != inputParameters && (null == p.Name || !inputParameters.ContainsKey(p.Name)))
                        {
                            // The parameter will probably be requested, unless it will be defaulted.
                            // CI parameters can be defaulted
                            if (p is ConfidenceIntervalParameter cip)
                            {
                                if (cip.CanDefault && SdApplication.SoleInstance.Preferences.CanDefaultConfidenceInterval)
                                {
                                    // The CI can be defaulted; no decision!
                                }
                                else
                                {
                                    // The CI cannot be defaulted; use our standard decision
                                    return SdApplication.TemplateHost.CanCombine(p);
                                }
                            }
                            else
                            {
                                return SdApplication.TemplateHost.CanCombine(p);
                            }
                        }
                    }
                }
            }
            // If we get here, the operation's first step isn't gathering parameters, or the parameters cannot be placed in the top bar, or no parameters need gathering (at which point the operation shouldn't be kicked off automatically).
            return false;
        }

        /// <summary>
        /// The given operation may be about to be run.  Assume it is and set the interface appropriately.
        /// </summary>
        /// <param name="processor"></param>
        /// <param name="operation"></param>
        /// <param name="context"></param>
        private StepOutput SetInterfaceAndTryToRun(ITemplateProcessor processor, Operation operation, ParameterBag context)
        {
            // Iff the operation has some initial parameters that can be batched, we should start it and let it populate those parameters
            bool shouldRun = ShouldRunOperationOnSelection(operation, context);
            pnlFollowOnInstructions.Visible = !shouldRun;
            if (!shouldRun)
                return null; // Cannot be run now, as the operation has no initial parameters, so no results

            StepOutput results = processor.Execute(operation, context);
            if (null != results)
                NoteOperation(results, operation);
            return results;
        }

        private void cboOperation_SelectedIndexChanged(object sender, EventArgs e)
        {
#if !WATCH_EXCEPTIONS
            try
            {
#endif
                // If we're merely setting up the list, we still get events.  However, they're not user-triggered and should be ignored.
                if (settingUpSubOperations)
                    return;

                SDListItem selectedItem = (SDListItem)cboOperation.SelectedItem;
                Operation operation = TemplateFactory.Operations[selectedItem.Operation];
                MaybeRunSelectedOperation(operation);
#if !WATCH_EXCEPTIONS
            }
            catch (Exception ex)
            {
                PuntThroughEventLoop(ex);
            }
#endif
        }

        private void MaybeRunSelectedOperation(Operation operation)
        {
            bool shouldRun = ShouldRunOperationOnSelection(operation, knownParameters);
            pnlFollowOnInstructions.Visible = !shouldRun;
            tipVariables.Hide(cmdVariables);
            pnlVariables.Visible = false;
            if (InOperation)
            {
                // There's already an operation running; deal with it
                // The new operation may not auto-run, depending on whether it takes input or not.
                if (shouldRun)
                {
                    // This is only ever reached when the combo box is populated and an operation is run from there.
                    // Most of the time, that is a follow-on operation - which means it may need the original operation's data and certainly needs to know that the original operation was run.
                    // Therefore, pass the current parameters up the stack for use as input parameters for the (newly-changed) operation.
                    throw new SelectedOperationChangedException(knownParameters);
                }
                CancelCurrentOperation();
            }
            else
            {
                // No operation, try to run this one!
                if (shouldRun)
                    DoCalculate();
            }
        }

        public bool IsOperationsPanelVisible => pnlOperations.Visible;

        private void optGroupsByColumn_CheckedChanged(object sender, EventArgs e)
        {
            SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier = !optGroupsByColumn.Checked;
            selectingData = false;
        }

        private void optGroupsByIdentifier_CheckedChanged(object sender, EventArgs e)
        {
            SdApplication.SoleInstance.Preferences.SelectGroupsByIdentifier = optGroupsByIdentifier.Checked;
            selectingData = false;
        }

        internal bool SelectingData => selectingData;

        private void frmMain_HelpButtonClicked(object sender, CancelEventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ShowHelp(this);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Showing help failed due to an internal error", ex, false);
            }
        }

        private void frmMain_HelpRequested(object sender, HelpEventArgs hlpevent)
        {
            if (hlpevent.Handled) return;
            hlpevent.Handled = true;
            try
            {
                ShowHelp();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Showing help failed due to an internal error", ex, false);
            }
        }

        private void ShowHelp()
        {
            // Check for hovering over a menu item
            if (lastSeenMenuItemTag is Dictionary<string, string> tags)
            {
                if (tags.TryGetValue("help", out string menuTopic))
                {
                    SdApplication.SoleInstance.ShowHelp(this, menuTopic);
                    return;
                }
                if (tags.TryGetValue("operation", out string operationName))
                {
                    if (TemplateFactory.Operations.TryGetValue(operationName, out Operation operation))
                    {
                        if (null != operation.HelpContext)
                        {
                            string operationTopic = operation.HelpContext.Url ?? operation.HelpContext.ChmId.ToString();
                            SdApplication.SoleInstance.ShowHelp(this, operationTopic);
                            return;
                        }
                    }
                }
            }
            if (null == ActiveMdiChild)
            {
                SdApplication.SoleInstance.ShowHelp(this);
                return;
            }
            SdApplication.SoleInstance.ActiveWindow.Window.ShowHelp();
        }

        private void contentsAndIndexToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ShowHelp(this, "1000");
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Showing help contents failed due to an internal error", ex, false);
            }
        }

        private void methodSelectionToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ActiveHelpTopic = 1213;
                SdApplication.SoleInstance.ShowHelp(this);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Showing help failed due to an internal error", ex, false);
            }
        }

        private bool cancelProgressPressed;

        // A calculation shows its progress once it has taken this long.  Most take a few milliseconds, and the bar then only flashed at the
        // top left, while the document below it moved down and up again.
        internal const int ProgressDelay = 500;
        private readonly Stopwatch calculating = new();
        private long? progressEnded;
        private (string Description, bool Measured)? progressToShow;

        internal void StartProgress(string operationDescription, bool provideProgress)
        {
            const int gapBetweenParts = 50;
            // The parts of one calculation follow each other at once, and their times count together.
            if (!calculating.IsRunning || calculating.ElapsedMilliseconds - progressEnded > gapBetweenParts)
                calculating.Restart();
            progressEnded = null;
            progressToShow = (operationDescription, provideProgress);
            cancelProgressPressed = false;
        }

        private void ShowProgress(string operationDescription, bool provideProgress)
        {
            progressToShow = null;
            ShowPanel(PanelType.Progress, false);
            progressBar.Style = provideProgress ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            progressBar.Value = 0;
            lblProgress.Text = operationDescription;
        }

        internal bool UpdateProgress(double fractionComplete)
        {
            if (progressToShow is var (description, measured))
            {
                // Until then nothing is drawn and no key or click is taken, as in a calculation without progress.
                if (calculating.ElapsedMilliseconds < ProgressDelay)
                    return false;
                ShowProgress(description, measured);
            }
            // Prevent overzealous input causing exceptions
            if (ProgressBarStyle.Marquee != progressBar.Style)
            {
                if (fractionComplete < 0)
                    fractionComplete = 0;
                else if (fractionComplete > 1)
                    fractionComplete = 1;
                progressBar.Value = (int)(progressBar.Maximum * fractionComplete);
            }
            Application.DoEvents(); // Force the display to update, and catch any cancellations
            bool retVal = cancelProgressPressed;
            cancelProgressPressed = false;
            return retVal;
        }

        // Idempotent
        internal void FinishProgress()
        {
            bool notShown = progressToShow != null;
            progressToShow = null;
            progressEnded = calculating.ElapsedMilliseconds;
            if (pnlProgress.Visible)
            {
                progressBar.Value = 0;
                lblProgress.Text = string.Empty;
                ShowPanel(PanelType.Default, false);
            }
            else if (notShown && currentPanelType != PanelType.Default)
                ShowPanel(PanelType.Default, false);   // as after a calculation that has shown its progress
        }

        private void tabWindows_MouseDown(object sender, MouseEventArgs e)
        {
            try
            {
                if (e.Button == MouseButtons.Left) TabsOnlyPassing();
                if (e.Button == MouseButtons.Right)
                {
                    lastClickedTabIndex = -1;
                    for (int i = 0; i < tabWindows.TabCount; i++)
                    {
                        Rectangle box = tabWindows.GetTabRect(i);
                        if (box.Contains(e.Location))
                        {
                            lastClickedTabIndex = i;
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                EatException(ex);
            }
        }

        /// <remarks>The return value may contain key->null for optional blank parameters.  It is up to the caller to handle this.</remarks>
        internal ParameterBag FillAndValidateCombinedParameters(ITemplateHost host, ITemplateProcessor processor, ParameterBag context, IList<Parameter> outstandingParameters)
        {
            bool unseen = true;
            DrawingControl.SuspendDrawing(pnlTop);
            try
            {
                ParameterBag outputParameters = new();
                StartCombinedParameters();
                bool willDisplayAtLeastOneParameter = false;
                string cancelSkipsParameterString = null;
                bool atLeastOneNonCancel = false;
                foreach (Parameter parameter in outstandingParameters)
                {
                    // Common preprocessing: 
                    if (null != parameter.RubricExpression)
                    {
                        string rubric = parameter.Rubric(processor, context);
                        if (null != rubric)
                        {
                            TableLayoutPanel tlp = GetUserInputTableForColumn(parameter.Column);

                            Label lbl = new()
                            {
                                Tag = parameter,
                                Padding = new Padding(0, 3, 0, 3),
                                AutoSize = true,
                                MaximumSize = LogicalToDeviceUnits(new Size(500, 500)),
                                Text = rubric
                            };
                            tlp.Controls.Add(lbl);
                            tlp.SetColumnSpan(lbl, 2);
                        }
                    }

                    InlineParameterPreparer preparer = new(context, this, processor);
                    parameter.Accept(preparer);
                    willDisplayAtLeastOneParameter |= null == preparer.FilledParameter;
                    if (null == preparer.FilledParameter)
                    {
                        // The parameter will be displayed.

                        // Check to see whether this parameter defines a value for skipping.  If so, set it.
                        if (null == parameter.CancelSkipsParameter)
                            atLeastOneNonCancel = true;
                        else
                        {
                            if (null == cancelSkipsParameterString)
                                cancelSkipsParameterString = parameter.CancelSkipsParameter;
                        }
                    }
                    else
                    {
                        // The parameter's been pre-filled; nothing is presented for this one.  Add it to the output.
                        outputParameters.Add(parameter.Name, preparer.FilledParameter);
                    }
                }
                IList<Parameter> parametersToValidate = new List<Parameter>(outstandingParameters);
                outstandingParameters.Clear();

                MaybeShowVariables(context);

                // Some parameters (notably CI parameters) may be defaulted - none will be shown.  If that's the case, don't show; just default them all!
                DrawingControl.ResumeDrawing(pnlTop);
                unseen = false;
                FillCombinedParameters(host, processor, context, willDisplayAtLeastOneParameter, atLeastOneNonCancel ? null : cancelSkipsParameterString, parametersToValidate, ref outputParameters);
                return outputParameters;
            }
            finally
            {
                // Make absolutely certain we haven't suspended layout on pnlUser and not fixed that.
                TableLayoutPanel tlp = GetUserInputTable();
                if (null != tlp)
                {
                    foreach (Control col in tlp.Controls)
                    {
                        col.ResumeLayout(false);
                        col.PerformLayout();
                    }
                    tlp.ResumeLayout(false);
                    tlp.PerformLayout();
                }
                pnlUser.ResumeLayout();

                // Make absolutely certain a parameter doesn't survive between operations on the confidence interval drop-down
                cboConfidenceInterval.Tag = null;

                // Make absolutely certain the window doesn't lock up and become unable to repaint
                if (unseen) DrawingControl.ResumeDrawing(pnlTop);
            }
        }

        /// <summary>
        /// Return the i'th column in the user input table, creating it and any prior columns if necessary.  The columns are created with layout suspended.
        /// </summary>
        /// <param name="column"></param>
        /// <returns></returns>
        internal TableLayoutPanel GetUserInputTableForColumn(int column)
        {
            TableLayoutPanel tlp = GetUserInputTable();
            while (tlp.ColumnCount < column)
            {
                TableLayoutPanel colTlp = CreateUserInputColumn();
                colTlp.SuspendLayout();
                tlp.ColumnCount++;
                tlp.Controls.Add(colTlp);
                tlp.SetCellPosition(colTlp, new TableLayoutPanelCellPosition(tlp.ColumnCount - 1, 0));
                tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            }
            // Make use of the fact that we always create columns in the order 1..n, so controls[i-1] is the control that was created i'th in sequence and hence the control in column i.
            return (TableLayoutPanel)tlp.Controls[column - 1];
        }

        /// <summary>Offer information about data already supplied, without adding instructions to the parameter controls.</summary>
        private void MaybeShowVariables(ParameterBag context)
        {
            bool shouldShow = false;
            StringBuilder sb = new();
            IList<Operation> ops = BuildOperationHistory(context);
            foreach (KeyValuePair<string, FilledParameter> pair in context.Pairs)
            {
                if (null != pair.Value && pair.Value.IsInputParameter && pair.Value.IsDataFrame
                    && null != TryToFindParameterLabel(ops, context, pair.Key))
                {
                    if (shouldShow) sb.AppendLine();
                    shouldShow = true;
                    foreach (IVariable variable in pair.Value.AsDataFrame.Variables)
                        sb.AppendLine(variable?.Title ?? "(unnamed)");
                }
            }
            string toolTipText = sb.ToString().TrimEnd();
            cmdVariables.Tag = shouldShow ? toolTipText : null;
            cmdVariables.AccessibleDescription = shouldShow
                ? tipVariables.ToolTipTitle + Environment.NewLine + toolTipText : string.Empty;
            tipVariables.SetToolTip(cmdVariables, toolTipText);
            pnlVariables.Visible = shouldShow;
        }

        private IList<Operation> BuildOperationHistory(ParameterBag context)
        {
            List<Operation> ops = new();
            if (null != mostRecentOperation)
                ops.Add(mostRecentOperation);
            if (null != context)
            {
                if (context.ContainsKey(OPERATION_MEMORY_NAME))
                {
                    foreach (string operationName in context[OPERATION_MEMORY_NAME].AsStringList)
                    {
                        if (TemplateFactory.Operations.TryGetValue(operationName, out Operation op))
                        {
                            if (!ops.Contains(op))
                                ops.Add(op);
                        }
                    }
                }
            }
            return ops;
        }

        private static string TryToFindParameterLabel(IEnumerable<Operation> ops, ParameterBag context, string parameterName)
        {
            foreach (Operation op in ops)
            {
                string parameterTitle = TryToFindParameterLabel(op.Steps, context, parameterName);
                if (null != parameterTitle)
                    return parameterTitle;
            }
            return null;
        }

        private static string TryToFindParameterLabel(IEnumerable<Step> steps, ParameterBag context, string parameterName)
        {
            foreach (Step step in steps)
            {
                // TODO: Handle branches correctly!
                if (step is ParametersStep)
                {
                    foreach (Parameter parameter in ((ParametersStep)step).Parameters)
                    {
                        if (parameterName.Equals(parameter.Name))
                        {
                            if (null != parameter.Title)
                                return parameter.Title;
                            return parameter.Prompt(new TemplateProcessor(SdApplication.SoleInstance), context);
                        }
                    }
                }
            }
            return null;
        }

        private void ClearCombinedParameters()
        {
            IntegratedConfidenceIntervalControlVisible = false;
            cboConfidenceInterval.Tag = null;
            conditionallyHiddenControls.Clear();
            if (HasUserInputTable())
            {
                Control table = GetUserInputTable();
                pnlUser.Controls.RemoveByKey(USER_INPUT_TABLE_NAME);
                table.Dispose();
            }
            cmdCalculate.Text = "R&un";
            cmdClose.Text = "&Return";
        }

        internal void StartCombinedParameters()
        {
            pnlUser.SuspendLayout();
            ClearCombinedParameters();
            TableLayoutPanel tlp = CreateUserInputTable();
            tlp.SuspendLayout();
            pnlUser.Controls.Add(tlp);
        }

        private static TableLayoutPanel CreateUserInputColumn()
        {
            TableLayoutPanel tlp = new()
            {
                ColumnCount = 2,
                GrowStyle = TableLayoutPanelGrowStyle.AddRows,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                AutoSize = true,
                Location = new Point(0, 0),
                Margin = new Padding(6, 0, 6, 6)
            };
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return tlp;
        }

        private TableLayoutPanel CreateUserInputTable()
        {
            TableLayoutPanel tlp = new()
            {
                Name = USER_INPUT_TABLE_NAME,
                ColumnCount = 1,
                GrowStyle = TableLayoutPanelGrowStyle.AddColumns,
                Width = pnlUser.Width,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Tag = "TopLevelUserTable",
                Location = new Point(0, 0),
                Margin = new Padding(0, 0, 0, 0)
            };
            tlp.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // Expect to use at least one column if we're being created at all
            TableLayoutPanel col0 = CreateUserInputColumn();
            tlp.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tlp.Controls.Add(col0);
            tlp.SetCellPosition(col0, new TableLayoutPanelCellPosition(tlp.ColumnCount - 1, 0));

            return tlp;
        }

        public void ToggleFilters()
        {
            if (ActiveMdiChild is IGrid)
                ((frmSpreadsheetGear)ActiveMdiChild).ToggleFilters();
        }

        /// <summary>
        /// If there is a grid presently displayed in the top bar, return it.  Otherwise return null.
        /// </summary>
        /// <returns></returns>
        private WorkbookView FindGridOrNull()
        {
            return FindGridOrNull(GetUserInputTable());
        }

        private static WorkbookView FindGridOrNull(Control root)
        {
            foreach (Control child in root.Controls)
            {
                if (child is WorkbookView)
                    return (WorkbookView)child;
                if (child.Controls.Count > 0)
                {
                    WorkbookView found = FindGridOrNull(child);
                    if (null != found)
                        return found;
                }
            }
            // If we get here, there's no grid
            return null;
        }

        internal void CheckCombinedParameterVisibilityAndMaybeResize(Control sender)
        {
            while (null != sender)
            {
                if ("TopLevelUserTable".Equals(sender.Tag))
                    break;
                sender = sender.Parent;
            }
            if (null != sender)
            {
                ParameterBag ambientParameters = new();
                ParameterBag context = fillCombinedParametersContext;
                ExtractCurrentValues(new TemplateProcessor(SdApplication.SoleInstance), ambientParameters, context, false);
                if (null != context)
                {
                    // Add in ambient parameters; do not overwrite current parameters (which will include key->null for empty optional parameters)
                    foreach (KeyValuePair<string, FilledParameter> pair in context.Pairs)
                    {
                        if (!ambientParameters.ContainsKey(pair.Key))
                            ambientParameters.Add(pair.Key, pair.Value);
                    }
                }
                // Remove empty optional parameters
                List<string> keysToRemove = new();
                foreach (KeyValuePair<string, FilledParameter> pair in ambientParameters.Pairs)
                    if (null == pair.Value)
                        keysToRemove.Add(pair.Key);
                foreach (string keyToRemove in keysToRemove)
                    ambientParameters.Remove(keyToRemove);

                if (CheckCombinedParameterVisibility(ambientParameters))
                    ResizeContainer(true);
            }
        }

        // The controls of the options in the top bar that their own conditions have hidden.  A control reads as not visible while the
        // area that holds it is off the screen, and the first check of a set of options runs before that area is shown (after a data
        // selection, for one): compared with what the control reads, a question whose condition was not met stayed in view until
        // another choice was changed.  The setting made here is kept, and the check goes by it.
        private readonly HashSet<Control> conditionallyHiddenControls = new();

        /// <returns>true if at least one control's visibility was changed (and hence the container might need to resize)</returns>
        private bool CheckCombinedParameterVisibility(ParameterBag ambientParameters)
        {
            TableLayoutPanel tlp = GetUserInputTable();
            ITemplateProcessor processor = null;
            bool layoutSuspended = false;
            bool atLeastOneVisibilityChange = false;

            try
            {
                foreach (Control column in tlp.Controls)
                {
                    // "Column" is slightly confusing: each "column" in tlp is another TableLayoutPanel that itself has two columns (typically one for labels and another for rubrics).
                    TableLayoutPanel thisColumn = (TableLayoutPanel)column;
                    foreach (Control control in thisColumn.Controls)
                    {
                        if (null != control.Tag)
                        {
                            Parameter parameter = (Parameter)control.Tag;

                            // We may need to turn on/off this control's display completely depending on whether we're acquiring it or not.
                            if (parameter.HasAcquireIfTrue)
                            {
                                if (null == processor)
                                    processor = new TemplateProcessor(SdApplication.SoleInstance);
                                bool shouldAcquire = parameter.AcquireIfTrue(processor, ambientParameters);
                                if (control.Visible != shouldAcquire || conditionallyHiddenControls.Contains(control) == shouldAcquire)
                                {
                                    if (shouldAcquire) conditionallyHiddenControls.Remove(control);
                                    else conditionallyHiddenControls.Add(control);
                                    atLeastOneVisibilityChange = true;
                                    if (!layoutSuspended)
                                    {
                                        foreach (Control col in tlp.Controls)
                                            col.SuspendLayout();
                                        tlp.SuspendLayout();
                                        layoutSuspended = true;
                                    }
                                    control.Visible = shouldAcquire;
                                }
                            }

                            // We may need to enable/disable some radio or dropdown options if this is an option parameter
                            if (parameter is OptionParameter optionParameter)
                            {
                                if (control is ComboBoxEx cbo)
                                {
                                    // Options and drop-down entries have a 1:1 correspondence.  Iterate through each setting enabled as necessary.
                                    for (int i = 0; i < optionParameter.Options.Count; i++)
                                    {
                                        OptionOption oo = optionParameter.Options[i];
                                        if (oo.HasAvailableIf)
                                        {
                                            if (null == processor)
                                                processor = new TemplateProcessor(SdApplication.SoleInstance);
                                            bool available = oo.AvailableIf(processor, ambientParameters);
                                            ComboBoxExItem item = (ComboBoxExItem)cbo.Items[i];
                                            item.Enabled = available;
                                        }
                                    }
                                    cbo.EnsureEnabledSelection();
                                }
                                else
                                {
                                    // TODO: Implement for radio buttons
                                }
                            }
                        }
                    }
                }
            }
            finally
            {
                if (layoutSuspended)
                {
                    foreach (Control col in tlp.Controls)
                    {
                        col.ResumeLayout(false);
                        col.PerformLayout();
                    }
                    tlp.ResumeLayout(true);
                }
            }
            return atLeastOneVisibilityChange;
        }

        /// <summary>
        /// A control is useful if a tab would stop on it, and it is not a label or panel (for some reason, the selection logic stops on those even though they are not TabStops).
        /// </summary>
        /// <param name="c">The control to be tested</param>
        /// <param name="outputControlsAreUseful"></param>
        /// <returns>true if the control is useful, false if not</returns>
        internal static bool IsUsefulControl(Control c, bool outputControlsAreUseful)
        {
            if (c is Label
                || c is TableLayoutPanel
                || c is Panel
                || c is CheckBox
                || c is ComboBox
                || c is RadioButton
                || c is VerticalLabel
                || c is GroupBox)
                return false;

            if (!c.Visible)
                return false;

            if (outputControlsAreUseful)
                return true;

            return !(c.Tag is Parameter && c.Tag is SpecialParameter && "report".Equals(((SpecialParameter)c.Tag).SpecialType));
        }

        internal void SelectFirstUsefulControlIn(Control c)
        {
            Control next = c;
            do
            {
                // Find the next useful control.
                // To prevent infinite loops, we also check for coming back to the control we tabbed from, and stop if so.
                next = GetNextControl(next, true);
                if (null == next)
                    break;
                if (next == c)
                    break;
            } while (!IsUsefulControl(next, true));
            if (null != next)
            {
                next.Select();
                next.Focus();
                if (next is DataGridView)
                    SendKeys.Send("{tab}+{tab}");
            }
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="host"></param>
        /// <param name="processor"></param>
        /// <param name="context"></param>
        /// <param name="shouldShow"></param>
        /// <param name="cancelSkipsParameterString"></param>
        /// <param name="parametersToValidate"></param>
        /// <param name="outputParameters"></param>
        /// <remarks>This may return key->null in outputParameters for optional empty parameters.  It is up to the caller to deal with this.</remarks>
        internal void FillCombinedParameters(ITemplateHost host, ITemplateProcessor processor, ParameterBag context, bool shouldShow, string cancelSkipsParameterString, ICollection<Parameter> parametersToValidate, ref ParameterBag outputParameters)
        {
            TableLayoutPanel tlp = GetUserInputTable();
            foreach (Control col in tlp.Controls)
            {
                col.ResumeLayout(false);
                col.PerformLayout();
            }
            tlp.ResumeLayout(true);
            pnlUser.ResumeLayout();
            CheckCombinedParameterVisibility(context);

            if (!shouldShow)
            {
                bool allValid = ExtractCurrentValues(processor, outputParameters, context, true);
                if (!allValid)
                {
                    // TODO: How on earth do we get people to set valid parameters when the defaults are invalid and we're not supposed to show them anything?
                }
                ClearCombinedParameters();
                return;
            }

            // If we get here, at least one parameter should be shown.
            try
            {
                fillCombinedParametersContext = context;
                PushPanel(PanelType.Operations, true);
                SelectFirstUsefulControlIn(tlp); // Must be performed once the operations panel is visible, as Select() only selects controls whose parents are all visible.
                using (new DefaultCursor())
                {
                    cmdCalculate.Text = "R&un";
                    if (cancelSkipsParameterString != null)
                        cmdClose.Text = cancelSkipsParameterString;
                    else
                    {
                        // We use cancel if we're in a follow-on operation that requires input (i.e. if pressing the button would lead to the option of closing the whole thing rather than an auto-close)
                        // #573: Always show Cancel
                        // cmdClose.Text = ShouldShowClose() ? "C&ancel" : "C&ancel";
                        cmdClose.Text = "&Return";
                        picArrowAcross.Visible = true;
                    }
                    while (true)
                    {
                        inputtingData = true;
                        okPressed = false;
                        cancelPressed = false;
                        DoNestedEventLoop();

                        // Did we fall out of the loop?
                        if (!(okPressed || cancelPressed))
                        {
                            outputParameters = null;
                            return;
                        }

                        // Did the user cancel?
                        if (cancelPressed)
                        {
                            // Are all the parameters skippable?
                            bool allSkippable = CheckAllParametersSkippable(tlp);
                            outputParameters = allSkippable ? new ParameterBag() : null;
                            return;
                        }
                        bool allValid = ExtractCurrentValues(processor, outputParameters, context, true);
                        if (allValid)
                        {
                            string validationResult = null;
                            foreach (Parameter outstandingParameter in parametersToValidate)
                            {
                                if (null != outstandingParameter.Validators)
                                    foreach (Validator validator in outstandingParameter.Validators)
                                    {
                                        bool shouldTest = (!validator.HasTestIfTrueExpression) || (bool)processor.Evaluate(validator.TestIfTrueExpression, outputParameters);
                                        if (shouldTest)
                                        {
                                            validationResult = SdApplication.SoleInstance.Validate(validator, outstandingParameter, outputParameters, outstandingParameter.ValidationFailMessage);
                                            if (null != validationResult)
                                                break;
                                        }
                                    }
                                if (null != validationResult)
                                    break;
                            }
                            allValid &= null == validationResult;
                            if (!allValid)
                                SdApplication.SoleInstance.MsgboxX(validationResult, MessageBoxButtons.OK, MessageBoxIcon.Warning, "StatsDirect", false);
                        }
                        if (allValid)
                        {
                            break;
                        }

                        // Otherwise, at least one parameter's invalid and focus should already have been set to it.  Go round again.
                    }
                }
            }
            finally
            {
                fillCombinedParametersContext = null;
                cmdCalculate.Text = "R&un";
                cmdClose.Text = "&Return";
                picArrowAcross.Visible = false;
                PopPanel(true);
            }

            ClearCombinedParameters();
        }

        void DoNestedEventLoop()
        {
            // wait here until user presses OK or Cancel, or does something else suitable
            do
            {
                Application.DoEvents(); // HACK: Force an inner event loop
                PageMenus.ReviewWhileWaiting();
                Thread.Sleep(5);
            } while (inputtingData);
            if (null != puntedException)
            {
                Exception ex = puntedException;
                puntedException = null;
                throw ex;
            }
        }

        /// <remarks>Note that outputParameters will contain key->null for parameters that are optional and missing.  Callers must be able to deal with this.</remarks>
        /// <returns>true if doValidation is false, true if everything's valid, false if there are any validation errors</returns>
        bool ExtractCurrentValues(ITemplateProcessor processor, ParameterBag outputParameters, ParameterBag context, bool doValidation)
        {
            bool allValid = true;
            Control firstInvalidControl = null;
            TableLayoutPanel tlp = GetUserInputTable();
            if (null != tlp)
            {
                foreach (Control column in tlp.Controls)
                {
                    foreach (Control control in column.Controls)
                    {
                        Control invalidControlOrNull = ExtractCurrentValue(processor, control, outputParameters, context,
                                                                           doValidation);
                        if (null != invalidControlOrNull && null == firstInvalidControl)
                            firstInvalidControl = invalidControlOrNull;
                        allValid &= null == invalidControlOrNull;
                    }
                }
            }
            // The CI combo may also be in use
            Control iC = ExtractCurrentValue(processor, cboConfidenceInterval, outputParameters, context, doValidation);
            allValid &= null == iC;
            if (null != iC && null == firstInvalidControl)
                firstInvalidControl = iC;
            if (!allValid /* && null != firstInvalidControl - always the case */)
            {
                PointOut(firstInvalidControl);
                // System.Media.SystemSounds.Exclamation.Play(); 
            }
            return allValid;
        }

        /// <summary>
        /// Marks the first question that still needs an answer, or a different one, and gives it the keyboard.  Where one of several options is to be
        /// chosen, all of them are marked, the heading says so, and the choice stays with the user: Windows Forms chooses a radio button that is given
        /// the keyboard, so until 5.4.28 the next click on Run went on with the first option.
        /// </summary>
        private void PointOut(Control answer)
        {
            Color marked = Color.FromArgb(192, 255, 255);
            if (answer is not RadioButton first)
            {
                answer.BackColor = marked;
                answer.Focus();
                return;
            }
            Control options = first.Parent;
            bool markedBefore = options.BackColor == marked;
            options.BackColor = marked;
            first.AutoCheck = false;
            try { first.Focus(); }
            finally
            {
                first.AutoCheck = true;
                first.TabStop = true;
            }
            if (markedBefore) return;
            var question = options.Parent as GroupBox;
            string heading = question?.Text;
            Size least = question?.MinimumSize ?? Size.Empty;
            if (question != null)
            {
                question.Text = heading + " - please choose one";
                question.MinimumSize = new Size(Math.Max(least.Width, TextRenderer.MeasureText(question.Text, question.Font).Width + LogicalToDeviceUnits(20)), least.Height);
            }
            foreach (RadioButton option in options.Controls.OfType<RadioButton>()) option.CheckedChanged += Answered;

            void Answered(object sender, EventArgs e)
            {
                foreach (RadioButton option in options.Controls.OfType<RadioButton>()) option.CheckedChanged -= Answered;
                options.ResetBackColor();
                if (question == null) return;
                question.Text = heading;
                question.MinimumSize = least;
            }
        }

        private TableLayoutPanel GetUserInputTable()
        {
            return (TableLayoutPanel)pnlUser.Controls[USER_INPUT_TABLE_NAME];
        }

        /// <returns>true if no parameters shown or all skippable, false if there are any required parameters</returns>
        bool CheckAllParametersSkippable(TableLayoutPanel tlp)
        {
            bool allSkippable = true;
            foreach (Control control in tlp.Controls)
            {
                bool skippable = CheckParameterSkippable(control);
                allSkippable &= skippable;
            }
            // The CI combo may also be in use
            allSkippable &= CheckParameterSkippable(cboConfidenceInterval);
            return allSkippable;
        }

        /// <returns>true if the parameter is skippable, false if required.</returns>
        static bool CheckParameterSkippable(Control control)
        {
            // We're interested in non-label controls that have been tagged with parameters.
            // Labels are uninteresting as they'll never contain a useful user-entered value.
            if (control.Tag is Parameter && !(control is Label))
            {
                Parameter parameter = (Parameter)control.Tag;
                return null != parameter.CancelSkipsParameter;
            }

            // Don't care... so it's OK.
            return true;
        }

        /// <returns>null if the parameter is valid (or has no validation or validation is disabled), the control to be selected if the parameter fails validation.</returns>
        static Control ExtractCurrentValue(ITemplateProcessor processor, Control control, ParameterBag outputParameters, ParameterBag context, bool doValidation)
        {
            // We're interested in non-label controls that have been tagged with parameters.
            // Labels are uninteresting as they'll never contain a useful user-entered value.
            if (control.Tag is Parameter && !(control is Label))
            {
                // Hidden controls should never have their values extracted and are always OK.
                if (!control.Visible)
                    return null;

                Parameter parameter = (Parameter)control.Tag;
                InlineParameterValueExtractor extractor = new() { Context = context, Control = control, DoValidation = doValidation, OutputParameters = outputParameters, Processor = processor };
                try
                {
                    parameter.Accept(extractor);
                }
                catch (WorksheetNumberFormatException ex)
                {
                    SdApplication.SoleInstance.MsgboxX(ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Error, "Worksheet Data Selection", true);
                    return control;
                }
                return extractor.FailedValidationControl;
            }

            // If we get here, nothing about the control was invalid (but it may never have been a useful control at all!)
            return null;
        }

        [Serializable]
        private class SelectedOperationChangedException : TemplateExecutionHandlesMeSpeciallyException
        {
            public ParameterBag InputParameters { get; }
            public SelectedOperationChangedException(ParameterBag inputParameters)
            {
                InputParameters = inputParameters;
            }
        }

        // The second asking of a close that waited for questions.  A main window still open after it, and not waiting again, was refused.
        private void RetryClose()
        {
            closeRetryQueued = false;
            Close();
            if (!IsDisposed && !CloseIsPending)
                CloseCancelled?.Invoke();
        }

        private void frmMain_FormClosed(object sender, FormClosedEventArgs e)
        {
            // The process ends at the foot of this handler, so a handler added to FormClosed after this one never runs.
            // The AI connection closes here, first: Gemini's private folder, with Google's own copy of the sign-in, goes now.
            try
            {
                CloseLearningAtExit();
            }
            catch (Exception ex)
            {
                EatException(ex);
            }

            try
            {
                if (SdApplication.HasInstance)
                    SdApplication.SoleInstance.Shutdown();
            }
            catch (Exception ex)
            {
                EatException(ex);
            }

            // HACK: There are occasions when the main window is closed when we're in a DoEvents loop many levels down the stack.  This deals with the problem that the process can stick around.
            Environment.Exit(0);
        }

        private void frmMain_Shown(object sender, EventArgs e)
        {
            try
            {
                EnsureBuiltInMenuItemsCanShowHelp(mnuMain);

                // We're now ready to accept files from other StatsDirect instances.
                try { IpcListener.StartListening(); }
                catch (Exception ex) { EatException(ex); } // IPC is optional, the workspace and queued notices are not.

                // Open directly into the workspace. A file supplied at launch already has its document;
                // normal launches get a blank worksheet. Legacy calculator-only shortcuts stay pane-only.
                EnsureStartupDocument();

                // Background update dialogs can now be shown after the workspace is ready.
                SdApplication.SoleInstance.MainWindowIsShown();
            }
            catch (Exception ex)
            {
                EatException(ex);
            }
        }

        internal void EnsureStartupDocument()
        {
            if (MdiChildren.Length == 0 && ShowOpeningDialog)
                CreateGrid();
        }

        public void EnsureBuiltInMenuItemsCanShowHelp(ToolStrip toolStrip)
        {
            foreach (ToolStripItem candidate in toolStrip.Items)
            {
                if (candidate.Tag is string && ((string)candidate.Tag).StartsWith("#{") && ((string)candidate.Tag).Contains("help="))
                {
                    candidate.MouseEnter += menuItem_MouseEnter;
                    candidate.MouseLeave += menuItem_MouseLeave;
                    // candidate.BackColor = Color.PaleGreen;
                }
                if (candidate is ToolStripMenuItem && null != ((ToolStripMenuItem)candidate).DropDown)
                {
                    EnsureBuiltInMenuItemsCanShowHelp(((ToolStripMenuItem)candidate).DropDown);
                }
            }
        }

        private void EnsureBuiltInMenuItemsCanShowHelp(ToolStripDropDown toolStripDropDown)
        {
            foreach (ToolStripItem candidate in toolStripDropDown.Items)
            {
                if (candidate.Tag is string && ((string)candidate.Tag).StartsWith("#{") && ((string)candidate.Tag).Contains("help="))
                {
                    candidate.MouseEnter += menuItem_MouseEnter;
                    candidate.MouseLeave += menuItem_MouseLeave;
                    // candidate.BackColor = Color.PaleGreen;
                }
                if ((candidate as ToolStripMenuItem)?.DropDown != null)
                {
                    EnsureBuiltInMenuItemsCanShowHelp(((ToolStripMenuItem)candidate).DropDown);
                }
            }
        }

        public void UpdateFileList()
        {
            if (null == recentFileEntries)
            {
                recentFileEntries = new List<ToolStripMenuItem>();
            }
            else
            {
                // Remove current entries
                foreach (ToolStripMenuItem item in recentFileEntries)
                {
                    fileToolStripMenuItem.DropDownItems.Remove(item);
                }
                recentFileEntries.Clear();
            }
            IList<string> recentFiles = SdApplication.SoleInstance.RecentFiles;
            for (int i = 0; i < recentFiles.Count; i++)
            {
                string recentFile = recentFiles[i];
                ToolStripMenuItem menuItem = new()
                {
                    DisplayStyle = ToolStripItemDisplayStyle.Text,
                    Size = new Size(167, 22)
                };
                // 167,22 is merely a convenient magic size that came from the VS2005 designer; it may not be "right", but it works.
                string displayedFile = Formatting.ShortPath(recentFile);
                menuItem.Text = (i + 1).ToString() + ". " + displayedFile;
                if (!recentFile.Equals(displayedFile))
                    menuItem.ToolTipText = recentFile;
                menuItem.Tag = "#{path=" + recentFile + "|help=1148}";
                menuItem.MouseEnter += menuItem_MouseEnter;
                menuItem.MouseLeave += menuItem_MouseLeave;
                // menuItem.BackColor = Color.PaleGreen;
                menuItem.Click += RecentFileHandler;
                menuItem.MergeAction = MergeAction.Replace;
                fileToolStripMenuItem.DropDownItems.Insert(fileToolStripMenuItem.DropDownItems.Count - 2, menuItem);
                recentFileEntries.Add(menuItem);
            }
            fileListToolStripSeparator.Visible = recentFiles.Count > 0;
        }

        private void RecentFileHandler(object sender, EventArgs e)
        {
            ToolStripMenuItem menuItem = (ToolStripMenuItem)sender;
            object tagObject = ToTagObject(menuItem);
            if (!(tagObject is Dictionary<string, string>))
                return;
            Dictionary<string, string> tagDictionary = (Dictionary<string, string>)tagObject;
            if (!tagDictionary.TryGetValue("path", out string fileName))
                return;
            if (null == fileName)
                return;

            OpenFile(fileName, true);
        }

        private void aboutsStatsDirectToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ShowOrQueueDialog(new frmAbout(), null);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't show About form due to an internal error", ex, false);
            }
        }

        private void openToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                OpenFile();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't open file due to an internal error", ex, false);
            }
        }

        private void helpToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                ShowHelp();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Couldn't show help due to an internal error", ex, false);
            }
        }

        private void cutToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!TryCalculatorEdit("cut")) SdApplication.SoleInstance.ActiveWindow?.EditCut();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Cut failed due to an internal error", ex, false);
            }
        }

        private void EditHistory(bool redo)
        {
            try
            {
                if (TryCalculatorEdit(redo ? "redo" : "undo")) return;
                if (redo) (ActiveMdiChild as StatsDirectForm)?.EditRedo();
                else (ActiveMdiChild as StatsDirectForm)?.EditUndo();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError(redo ? "Redo failed" : "Undo failed", ex, false);
            }
        }

        private void copyToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!TryCalculatorEdit("copy")) SdApplication.SoleInstance.ActiveWindow?.EditCopy();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Copy failed due to an internal error", ex, false);
            }
        }

        private void pasteToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (!TryCalculatorEdit("paste")) SdApplication.SoleInstance.ActiveWindow?.EditPaste();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Paste failed due to an internal error", ex, false);
            }
        }

        private void printToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ActiveWindow.Print();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Print failed due to an internal error", ex, false);
            }
        }

        private void cmdHelp_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ShowCurrentHelp();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Show help failed due to an internal error", ex, false);
            }
        }

        private void cascadeToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                LayoutMdi(MdiLayout.Cascade);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Layout failed due to an internal error", ex, false);
            }
        }

        private void tileHorizontallyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                LayoutMdi(MdiLayout.TileHorizontal);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Layout failed due to an internal error", ex, false);
            }
        }

        private void tileVerticallyToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                LayoutMdi(MdiLayout.TileVertical);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Layout failed due to an internal error", ex, false);
            }
        }

        private void arrangeIconsToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                LayoutMdi(MdiLayout.ArrangeIcons);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Layout failed due to an internal error", ex, false);
            }
        }

        private void maximiseToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                if (null != ActiveMdiChild)
                    ActiveMdiChild.WindowState = FormWindowState.Maximized;
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Maximise failed due to an internal error", ex, false);
            }
        }

        internal bool InOperation
        {
            get
            {
                // Walk the stack, finding out how many times we're defended against changed operations.  If we are, we must be in one.
                StackTrace trc = new();
                // Start at frame 1 (our caller) as we know that we don't have the attribute
                for (int frameOffset = 1; frameOffset < trc.FrameCount; frameOffset++)
                {
                    StackFrame frame = trc.GetFrame(frameOffset);
                    object[] customAttributes = frame.GetMethod().GetCustomAttributes(typeof(CallerHandlesChangedOperationAttribute), true);
                    if (customAttributes.Length > 0)
                        return true;
                }

                // If we get here and haven't seen the attribute, we're not defended against changed operations, so we can't be in an operation.
                return false;
            }
        }

        public bool AppendToolStrip(ToolStrip sourceToolStrip)
        {
            return ToolStripManager.Merge(sourceToolStrip, toolStrip);
        }

        public bool RemoveToolStrip(ToolStrip toolStripToRemove)
        {
            return ToolStripManager.RevertMerge(toolStrip, toolStripToRemove);
        }

#if ALLOW_OPTIONAL_UNMANAGED_CODE
        /// <summary>
        /// Use unmanaged code to activate the specified MDI child window, avoiding flicker.
        /// </summary>
        /// <param name="childToActivate"></param>
        public new void ActivateMdiChild(Form childToActivate)
        {
            try
            {
                if (ActiveMdiChild != childToActivate)
                {
                    MdiClient mdiClient = GetMDIClient();

                    int pos = mdiClient.Controls.IndexOf(childToActivate);
                    if (pos < 0)
                        throw new InvalidOperationException("MDIChild form not found");
                    Control form = pos == 0 ? mdiClient.Controls[1] : mdiClient.Controls[pos - 1];


                    // flag indicating whether to activate previous or next MDIChild
                    IntPtr direction = new(pos == 0 ? 1 : 0);
                    NativeMethods.SendMessage(mdiClient.Handle, NativeMethods.WM_MDINEXT, form.Handle, direction);
                }
            }
            catch (Exception)
            {
                // Deliberately do nothing.  The child has not activated; the user will have to try again.
                // This happens unexpectedly - I *think* the Controls collection may be updated on another thread while this code is running.
            }
        }

        public MdiClient GetMDIClient()
        {
            foreach (Control c in Controls)
            {
                if (c is MdiClient)
                    return (MdiClient)c;
            }
            throw new InvalidOperationException("No MDIClient !!!");
        }
#endif

        private void cmdSelectionHelp_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.ShowCurrentHelp();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Show help failed due to an internal error", ex, false);
            }
        }

        private void cmdCancelProgress_Click(object sender, EventArgs e)
        {
            cancelProgressPressed = true;
        }

        private void newToolStripButton_Click(object sender, EventArgs e)
        {
            try
            {
                CreateNewInstanceOfCurrentWindow();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Create new window failed due to an internal error", ex, false);
            }
        }

        private void CreateNewInstanceOfCurrentWindow()
        {
            if (null == SdApplication.SoleInstance.ActiveWindow
                || null == SdApplication.SoleInstance.ActiveWindow.Window)
            {
                CreateGrid();
            }
            else
            {
                StatsDirectForm activeWindow = SdApplication.SoleInstance.ActiveWindow.Window;
                if (activeWindow is IGrid)
                    CreateGrid();
                else if (activeWindow is IReport)
                    CreateReport();
                else if (activeWindow is IScriptWindow)
                    CreateScriptWindow();
            }
        }

        internal IReport SelectedReportWindow => (IReport)(ExistingReportDestination ?? CreateReport());

        internal StatsDirectForm ExistingReportDestination
        {
            get
            {
                if (!IsOpenReport(lastSelectedReport))
                {
                    lastSelectedReport = tabWindows.TabPages.Cast<TabPage>()
                        .Select(tab => (tab.Tag as WindowInformation)?.Window)
                        .LastOrDefault(IsOpenReport);
                }
                return lastSelectedReport;
            }
        }

        private static bool IsOpenReport(StatsDirectForm window) =>
            window is IReport && !window.IsDisposed && !window.Disposing;

        private void saveContextMenuToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WindowInformation lastClickedTab = TabStripLastClickedTab();
                lastClickedTab?.Window.SaveContents();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that could not be written or replaced, such as a file Windows does not let you replace: its message says what to do
                SdApplication.SoleInstance.FriendlyError("The file was not saved.", ex, false);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Save failed due to an internal error", ex, false);
            }
        }

        private void saveAsContextToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WindowInformation lastClickedTab = TabStripLastClickedTab();
                lastClickedTab?.Window.SaveAsContents();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that could not be written or replaced, such as a file Windows does not let you replace: its message says what to do
                SdApplication.SoleInstance.FriendlyError("The file was not saved.", ex, false);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Save failed due to an internal error", ex, false);
            }
        }

        private void printToolStripMenuItem1_Click(object sender, EventArgs e)
        {
            try
            {
                WindowInformation lastClickedTab = TabStripLastClickedTab();
                lastClickedTab?.Window.Print();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Print failed due to an internal error", ex, false);
            }
        }

        private void renameContextMenuToolStripTextBox_KeyPress(object sender, KeyPressEventArgs e)
        {
            try
            {
                if ('\n' == e.KeyChar || '\r' == e.KeyChar)
                {
                    string newName = renameContextMenuToolStripTextBox.Text.Trim();
                    if (!string.IsNullOrEmpty(newName))
                    {
                        WindowInformation lastClickedTab = TabStripLastClickedTab();
                        if (null != lastClickedTab)
                        {
                            lastClickedTab.FriendlyName = newName;
                        }
                    }

                    e.Handled = true;

                    tabContextMenuStrip.Close(ToolStripDropDownCloseReason.Keyboard);
                }
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Rename failed due to an internal error", ex, false);
            }
        }

        private void renameContextMenutoolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                renameContextMenuToolStripTextBox.Focus();
            }
            catch (Exception ex)
            {
                EatException(ex);
            }
        }

        private void tabContextMenuStrip_Opening(object sender, CancelEventArgs e)
        {
            try
            {
                WindowInformation lastClickedTab = TabStripLastClickedTab();
                if (null != lastClickedTab)
                {
                    bool isNew = lastClickedTab.IsNew;
                    renameContextMenuToolStripTextBox.Enabled = isNew;
                    renameContextMenutoolStripMenuItem.Enabled = isNew;
                    if (isNew)
                    {
                        renameContextMenuToolStripTextBox.Text = lastClickedTab.FriendlyName;
                    }

                }
            }
            catch (Exception ex)
            {
                EatException(ex);
            }
        }

        /// <summary>
        /// An exception has occurred that we don't want to present to the user.  Silently discard it.  A future implementation might log it for later debug purposes.
        /// </summary>
        internal static void EatException(Exception ex)
        {
            Utilities.DiagnosticLog.Write("exception eaten: " + ex);
        }

        private void cutContextMenuItem1_Click(object sender, EventArgs e)
        {
            try
            {
                WorkbookView workbookView = FindGridOrNull();
                if (null == workbookView)
                    return;
                workbookView.Cut();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Cut failed due to an internal error", ex, false);
            }
        }

        private void copyContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WorkbookView workbookView = FindGridOrNull();
                if (null == workbookView)
                    return;
                workbookView.Copy();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Copy failed due to an internal error", ex, false);
            }
        }

        private void pasteContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WorkbookView workbookView = FindGridOrNull();
                if (null == workbookView)
                    return;
                workbookView.Paste();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Paste failed due to an internal error", ex, false);
            }
        }

        private void pasteSpecialContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WorkbookView workbookView = FindGridOrNull();
                if (null == workbookView)
                    return;
                using frmPasteSpecial frm = new();
                frm.ShowDialog(this);
                if (!frm.UserCancelled)
                    workbookView.PasteSpecial(frm.PasteType, PasteOperation.None, false, false);
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Paste Special due to an internal error", ex, false);
            }
        }

        private void insertContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                InsertCells();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Insert Cells failed due to an internal error", ex, false);
            }
        }

        private void InsertCells()
        {
            WorkbookView workbookView = FindGridOrNull();
            if (null == workbookView)
                return;
            using frmInsertCells frm = new();
            frm.ShowDialog(this);
            if (!frm.UserCancelled)
            {
                workbookView.WithLock(() =>
                {
                    // Through the command manager, as in a worksheet window, so that Ctrl+Z in the grid undoes it
                    if (frm.IsEntire)
                    {
                        if (InsertShiftDirection.Right == frm.InsertShiftDirection)
                            frmSpreadsheetGear.ExecuteInsert(workbookView, workbookView.RangeSelection.EntireColumn);
                        else
                            frmSpreadsheetGear.ExecuteInsert(workbookView, workbookView.RangeSelection.EntireRow);
                    }
                    else
                    {
                        frmSpreadsheetGear.ExecuteInsert(workbookView, workbookView.RangeSelection, frm.InsertShiftDirection);
                    }
                });
            }
        }

        private void deleteContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                DeleteSpecial();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Delete cells failed due to an internal error", ex, false);
            }
        }

        private void DeleteSpecial()
        {
            WorkbookView workbookView = FindGridOrNull();
            if (null == workbookView)
                return;
            using frmDeleteSpecial frm = new();
            frm.ShowDialog(this);
            if (!frm.UserCancelled)
            {
                workbookView.WithLock(() =>
                {
                    if (frm.IsEntire)
                    {
                        if (DeleteShiftDirection.Left == frm.DeleteShiftDirection)
                            frmSpreadsheetGear.ExecuteDelete(workbookView, workbookView.RangeSelection.EntireColumn);
                        else
                            frmSpreadsheetGear.ExecuteDelete(workbookView, workbookView.RangeSelection.EntireRow);
                    }
                    else
                    {
                        frmSpreadsheetGear.ExecuteDelete(workbookView, workbookView.RangeSelection, frm.DeleteShiftDirection);
                    }
                });
            }
        }

        private void clearContentsContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WorkbookView workbookView = FindGridOrNull();
                if (null == workbookView)
                    return;
                workbookView.Focus();
                SendKeys.Send("{DEL}");
                Application.DoEvents(); // Force processing of events, in this case clearing the selection
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Clear Contents failed due to an internal error", ex, false);
            }
        }

        private void goToContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                GoToCell();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Go to cell failed due to an internal error", ex, false);
            }
        }

        private void GoToCell()
        {
            WorkbookView workbookView = FindGridOrNull();
            if (null == workbookView)
                return;
            string cell = SdApplication.SoleInstance.GetString("Enter the cell address, for example G54", "Go to cell", string.Empty);
            workbookView.WithLock(() =>
            {
                if (null != cell)
                    workbookView.ActiveWorksheet.Cells[cell].Activate();
            });
        }

        private void findAndReplaceContextMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                WorkbookView workbookView = FindGridOrNull();
                if (null == workbookView)
                    return;
                // TODO: Fix this rather nasty workaround once SpreadsheetGear has API support for its replace dialog
                workbookView.Focus();
                SendKeys.Send("^h");
                Application.DoEvents(); // Force processing of events, in this case showing the replace dialog
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Showing the find+replace dialog failed due to an internal error", ex, false);
            }
        }

        private void checkForUpdatesToolStripMenuItem_Click(object sender, EventArgs e)
        {
            try
            {
                SdApplication.SoleInstance.CheckForUpdates();
            }
            catch (Exception ex)
            {
                SdApplication.SoleInstance.FriendlyError("Checking for updates failed due to an internal error", ex, false);
            }
        }

        private int mostRecentModalMessageButtonPressed;
        private bool waitingForModalMessage;

        internal DialogResult ShowModalMessage(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, string[] labels = null)
        {
            // Sometimes a multiple click results in a second call before the dialog is fully set up.  If so, ignore the multiple clicks.  TODO: Speed up the presentation of the dialog box to reduce the chance of this happening.
            if (waitingForModalMessage)
                return DialogResult.Cancel;

            IButtonControl oldAcceptButton = AcceptButton;
            IButtonControl oldCancelButton = CancelButton;
            lblModalMessageText.Text = text;
            Bitmap rawIcon = IconFromMessageBoxIcon(icon);
            if (null != rawIcon)
                picModalMessageIcon.Image = rawIcon;
            SetupModalButtons(buttons, defaultButton);
            if (labels != null)
            {
                // The answers in the question's own words, in the buttons' order (Save, Don't Save, Cancel for Yes, No, Cancel)
                Button[] shown = { cmdModalMessage1, cmdModalMessage2, cmdModalMessage3 };
                for (int i = 0; i < shown.Length && i < labels.Length; i++) shown[i].Text = labels[i];
            }
            PushPanel(PanelType.ModalMessage, false);
            try
            {
                WaitForModalMessage();
                return DecodeModalButtons(buttons);
            }
            finally
            {
                AcceptButton = oldAcceptButton;
                CancelButton = oldCancelButton;
                PopPanel(true);
            }
        }

        private void SetupModalButtons(MessageBoxButtons buttons, MessageBoxDefaultButton defaultButton)
        {
            switch (buttons)
            {
                case MessageBoxButtons.AbortRetryIgnore:
                    cmdModalMessage1.Visible = true;
                    cmdModalMessage2.Visible = true;
                    cmdModalMessage3.Visible = true;
                    cmdModalMessage1.Text = "Abort";
                    cmdModalMessage2.Text = "Retry";
                    cmdModalMessage3.Text = "Ignore";
                    break;
                case MessageBoxButtons.OK:
                    cmdModalMessage1.Visible = true;
                    cmdModalMessage2.Visible = false;
                    cmdModalMessage3.Visible = false;
                    cmdModalMessage1.Text = "OK";
                    break;
                case MessageBoxButtons.OKCancel:
                    cmdModalMessage1.Visible = true;
                    cmdModalMessage2.Visible = true;
                    cmdModalMessage3.Visible = false;
                    cmdModalMessage1.Text = "OK";
                    cmdModalMessage2.Text = "Cancel";
                    CancelButton = cmdModalMessage2;
                    break;
                case MessageBoxButtons.RetryCancel:
                    cmdModalMessage1.Visible = true;
                    cmdModalMessage2.Visible = true;
                    cmdModalMessage3.Visible = false;
                    cmdModalMessage1.Text = "Retry";
                    cmdModalMessage2.Text = "Cancel";
                    CancelButton = cmdModalMessage2;
                    break;
                case MessageBoxButtons.YesNo:
                    cmdModalMessage1.Visible = true;
                    cmdModalMessage2.Visible = true;
                    cmdModalMessage3.Visible = false;
                    cmdModalMessage1.Text = "Yes";
                    cmdModalMessage2.Text = "No";
                    break;
                case MessageBoxButtons.YesNoCancel:
                    cmdModalMessage1.Visible = true;
                    cmdModalMessage2.Visible = true;
                    cmdModalMessage3.Visible = true;
                    cmdModalMessage1.Text = "Yes";
                    cmdModalMessage2.Text = "No";
                    cmdModalMessage3.Text = "Cancel";
                    CancelButton = cmdModalMessage3;
                    break;
                default:
                    throw new NotImplementedException();
            }

            Button db = null;
            switch (defaultButton)
            {
                case MessageBoxDefaultButton.Button1:
                    db = cmdModalMessage1;
                    break;
                case MessageBoxDefaultButton.Button2:
                    db = cmdModalMessage2;
                    break;
                case MessageBoxDefaultButton.Button3:
                    db = cmdModalMessage3;
                    break;
            }
            if (null != db)
            {
                AcceptButton = db;
                db.Focus();
            }
        }

        private DialogResult DecodeModalButtons(MessageBoxButtons buttons)
        {
            switch (buttons)
            {
                case MessageBoxButtons.AbortRetryIgnore:
                    switch (mostRecentModalMessageButtonPressed)
                    {
                        case 1:
                            return DialogResult.Abort;
                        case 2:
                            return DialogResult.Retry;
                        case 3:
                            return DialogResult.Ignore;
                        default:
                            return DialogResult.None;
                    }
                case MessageBoxButtons.OK:
                    switch (mostRecentModalMessageButtonPressed)
                    {
                        case 1:
                            return DialogResult.OK;
                        default:
                            return DialogResult.None;
                    }
                case MessageBoxButtons.OKCancel:
                    switch (mostRecentModalMessageButtonPressed)
                    {
                        case 1:
                            return DialogResult.OK;
                        case 2:
                            return DialogResult.Cancel;
                        default:
                            return DialogResult.None;
                    }
                case MessageBoxButtons.RetryCancel:
                    switch (mostRecentModalMessageButtonPressed)
                    {
                        case 1:
                            return DialogResult.Retry;
                        case 2:
                            return DialogResult.Cancel;
                        default:
                            return DialogResult.None;
                    }
                case MessageBoxButtons.YesNo:
                    switch (mostRecentModalMessageButtonPressed)
                    {
                        case 1:
                            return DialogResult.Yes;
                        case 2:
                            return DialogResult.No;
                        default:
                            return DialogResult.None;
                    }
                case MessageBoxButtons.YesNoCancel:
                    switch (mostRecentModalMessageButtonPressed)
                    {
                        case 1:
                            return DialogResult.Yes;
                        case 2:
                            return DialogResult.No;
                        case 3:
                            return DialogResult.Cancel;
                        default:
                            return DialogResult.None;
                    }
                default:
                    return DialogResult.None;
            }
        }

        private void WaitForModalMessage()
        {
            // wait here until user presses one of the modal dialog buttons or an equivalent key
            waitingForModalMessage = true;
            mnuMain.Enabled = false;
            // Disabling a form appears to pop any enabled form over the top of it.  Therefore, disable the active form last.  See #681.
            Form activeForm = ActiveMdiChild;

            // Beware!  If the message is popping up that there's unsaved data, then MdiChildren may change behind the scenes.  Be cautious.
            try
            {
                foreach (Form f in MdiChildren)
                    if (f != activeForm)
                        f.Enabled = false;
            }
            catch (IndexOutOfRangeException)
            {
                // Do nothing; the world has changed behind the scenes.
            }
            if (null != activeForm)
                activeForm.Enabled = false;
            do
            {
                Application.DoEvents(); // HACK: Force an inner event loop
                PageMenus.ReviewWhileWaiting();
                Thread.Sleep(5);
            } while (waitingForModalMessage);

            // If we still have a main form and menus (the user might have done strange things like close the window), re-enable them.
            if (null != mnuMain)
                mnuMain.Enabled = true;
            // Beware!  If the message is popping up that there's unsaved data, then MdiChildren may change behind the scenes.  Be cautious.
            try
            {
                foreach (Form f in MdiChildren)
                    f.Enabled = true;
            }
            catch (IndexOutOfRangeException)
            {
                // Do nothing; the world has changed behind the scenes.
            }
            if (null != puntedException)
            {
                Exception ex = puntedException;
                puntedException = null;
                throw ex;
            }
        }

        private void cmdModalMessage1_Click(object sender, EventArgs e)
        {
            mostRecentModalMessageButtonPressed = 1;
            waitingForModalMessage = false;
        }

        private void cmdModalMessage2_Click(object sender, EventArgs e)
        {
            mostRecentModalMessageButtonPressed = 2;
            waitingForModalMessage = false;
        }

        private void cmdModalMessage3_Click(object sender, EventArgs e)
        {
            mostRecentModalMessageButtonPressed = 3;
            waitingForModalMessage = false;
        }

        private static Bitmap IconFromMessageBoxIcon(MessageBoxIcon icon)
        {
            System.Drawing.Icon rawIcon;
            switch (icon)
            {
                case MessageBoxIcon.Asterisk:
                    // case MessageBoxIcon.Information:
                    rawIcon = SystemIcons.Asterisk;
                    break;
                case MessageBoxIcon.Error:
                    // case MessageBoxIcon.Hand:
                    // case MessageBoxIcon.Stop:
                    rawIcon = SystemIcons.Error;
                    break;
                case MessageBoxIcon.Exclamation:
                    // case MessageBoxIcon.Warning:
                    rawIcon = SystemIcons.Exclamation;
                    break;
                case MessageBoxIcon.None:
                    rawIcon = null;
                    break;
                case MessageBoxIcon.Question:
                    rawIcon = SystemIcons.Question;
                    break;
                default:
                    rawIcon = null;
                    break;
            }
            if (null == rawIcon)
                return null;
            System.Drawing.Icon sizedIcon = new(rawIcon, 40, 40);
            Bitmap bmp = new(sizedIcon.Width, sizedIcon.Height);
            Graphics gxMem = Graphics.FromImage(bmp);
            gxMem.DrawIcon(sizedIcon, 0, 0);
            gxMem.Dispose();
            return bmp;
        }


        private void cmdVariables_Click(object sender, EventArgs e)
        {
            const int durationMilliseconds = 10000;
            tipVariables.Show(tipVariables.GetToolTip(cmdVariables), cmdVariables, durationMilliseconds);
        }

        private void cmdModalMessageKeyPress(object sender, KeyPressEventArgs e)
        {
            switch (e.KeyChar)
            {
                case 'y':
                case 'Y':
                    e.Handled = FindAndFakeModalButtonPress("Yes");
                    break;
                case 'n':
                case 'N':
                    e.Handled = FindAndFakeModalButtonPress("No");
                    break;
                case 'c':
                case 'C':
                    e.Handled = FindAndFakeModalButtonPress("Cancel");
                    break;
            }
        }

        private bool FindAndFakeModalButtonPress(string buttonLabel)
        {
            int buttonNumber = 0;
            if (cmdModalMessage1.Text.Equals(buttonLabel))
                buttonNumber = 1;
            else if (cmdModalMessage2.Text.Equals(buttonLabel))
                buttonNumber = 2;
            else if (cmdModalMessage3.Text.Equals(buttonLabel))
                buttonNumber = 3;
            bool found = buttonNumber > 0;
            if (found)
            {
                mostRecentModalMessageButtonPressed = buttonNumber;
                waitingForModalMessage = false;
            }
            return found;
        }

        internal void NoteASubformCloseIsStarting()
        {
            InsideSubformClose = true;
        }

        internal void NoteASubformCloseIsCancelled()
        {
            InsideSubformClose = false;
            while (pendingPanelPops > 0)
            {
                PopPanel(true);
                pendingPanelPops--;
            }
        }

        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            base.ScaleControl(factor, specified);
            // Record the running scale factor used, for sizing controls we add dynamically where they don't do it themselves
            currentScaleFactor = new SizeF(currentScaleFactor.Width * factor.Width, currentScaleFactor.Height * factor.Height);
        }

        internal ComboBox IntegratedConfidenceIntervalControl => cboConfidenceInterval;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        internal bool IntegratedConfidenceIntervalControlVisible
        {
            get => pnlConfidenceInterval.Visible;
            set => pnlConfidenceInterval.Visible = value;
        }

        internal ContextMenuStrip InlineGridContextMenuStrip => contextMenuStrip;
    }
}

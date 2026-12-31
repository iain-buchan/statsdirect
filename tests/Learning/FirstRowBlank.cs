using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetDlgItem(IntPtr dialog, int id);

    /// <summary>Answers each message of the program with its first button, and keeps what it said.</summary>
    static System.Windows.Forms.Timer AnswerMessages(frmMain main, List<string> asked)
    {
        var timer = new System.Windows.Forms.Timer { Interval = 40 };
        IntPtr last = IntPtr.Zero;
        timer.Tick += (_, _) =>
        {
            IntPtr box = IntPtr.Zero;
            EnumThreadWindows(GetCurrentThreadId(), (window, _) =>
            {
                var name = new System.Text.StringBuilder(64);
                GetClassName(window, name, name.Capacity);
                if (name.ToString() == "#32770") box = window;
                return box == IntPtr.Zero;
            }, IntPtr.Zero);
            if (box != IntPtr.Zero)
            {
                var text = new System.Text.StringBuilder(1024);
                GetWindowText(GetDlgItem(box, 0xFFFF), text, text.Capacity);
                if (box != last) asked.Add(text.ToString());
                last = box;
                PostMessage(box, 0x0111 /* WM_COMMAND */, GetDlgItem(box, 6 /* IDYES */) != IntPtr.Zero ? 6 : 1, IntPtr.Zero);
                PostMessage(box, 0x0010 /* WM_CLOSE */, 0, IntPtr.Zero);
            }
            if ((bool)Field(main, "waitingForModalMessage"))
            {
                asked.Add(((System.Windows.Forms.Label)Field(main, "lblModalMessageText")).Text);
                ((System.Windows.Forms.Button)Field(main, "cmdModalMessage1")).PerformClick();
            }
            // a selection that was refused is asked for again: these tests give it once
            if ((bool)Field(main, "selectingData")) ((System.Windows.Forms.Button)Field(main, "cmdCancel")).PerformClick();
        };
        timer.Start();
        return timer;
    }

    /// <summary>
    /// Columns that are matched to a column of groups: each cell stays in the row of its group, or the selection is refused, whichever cells
    /// are blank and however far the selection reaches below the data.
    /// </summary>
    static async Task TestMatchedToGroups(frmMain main)
    {
        await WithGrid(main, "Matched to groups", grid =>
        {
            List<string> asked = new(), wrong = new();
            using var messages = AnswerMessages(main, asked);
            var view = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(grid, "workbookView");
            string Cell(IVariable variable, int i) => variable switch
            {
                ClassifierVariable c => c.Data[i] == StatsDirect.Numerics.Constant.MISSING ? "." : c.Groups.First(g => g.Id == c.Data[i]).Label,
                DoubleVariable d => d.Data[i] == StatsDirect.Numerics.Constant.MISSING ? "." : d.Data[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                _ => variable.DataAsObject(i) is { } o && o.ToString().Length > 0 ? o.ToString() : "."
            };
            string Taken(FrameParameter first, FrameParameter then, int from, int to, int shift, params int[] blank)   // blank: 1 to 6 in the groups, 11 to 16 beside them
            {
                view.GetLock();
                try
                {
                    var sheet = view.ActiveWorksheet;
                    sheet.Cells.Clear();
                    sheet.Cells[0, 0].Value = "group"; sheet.Cells[0, 1].Value = "value"; sheet.Cells[11, 3].Value = "a note";
                    for (int i = 1; i <= 6; i++)
                    {
                        if (!blank.Contains(i)) sheet.Cells[i, 0].Value = "g" + (i + 1) / 2;
                        if (!blank.Contains(10 + i)) sheet.Cells[i, 1].Value = 10 + i;
                    }
                    if (shift > 0) sheet.Cells[7, 1].Value = 17;
                }
                finally { view.ReleaseLock(); }
                ITemplateProcessor processor = new TemplateProcessor(new SavedRunHost(grid, new()));
                ParameterBag bag = new();
                string Fill(FrameParameter question, string cells)
                {
                    bool clears = question.ShouldClearSelectionFirst;
                    question.ShouldClearSelectionFirst = false;
                    Select(grid, cells);
                    try
                    {
                        foreach (var pair in new GridSelectionProcessor(grid).FillFrameParameter(question, processor, bag)?.Pairs ?? Enumerable.Empty<KeyValuePair<string, FilledParameter>>()) bag.AddInput(pair.Key, pair.Value.AsObject);
                        if (!bag.ContainsKey(question.Name)) return "refused";
                        IVariable variable = bag[question.Name].AsDataFrame.Variables[0];
                        return string.Join(",", Enumerable.Range(0, variable.Length).Select(i => Cell(variable, i)));
                    }
                    catch (StatsDirect.Utilities.TemplateOperationCancelledException) { return "refused"; }
                    finally { question.ShouldClearSelectionFirst = clears; }
                }
                string groups = Fill(first, $"A{from}:A{to}");
                return groups == "refused" ? groups : groups + " | " + Fill(then, $"B{from + shift}:B{to + shift}");
            }
            int checks = 0;
            foreach (Operation operation in TemplateFactory.Operations.Values.OrderBy(o => o.Name, StringComparer.Ordinal))
            {
                static IEnumerable<Parameter> Questions(IEnumerable<Step> steps) => steps.SelectMany(step => step switch
                {
                    ParametersStep asks => asks.Parameters,
                    TestStep test => Questions(test.TrueSteps).Concat(Questions(test.FalseSteps)),
                    _ => Enumerable.Empty<Parameter>()
                });
                FrameParameter[] frames = Questions(operation.Steps).OfType<FrameParameter>().Where(f => f.Name != null && f.CanSelect).ToArray();
                foreach (FrameParameter then in frames)
                    foreach (string name in (IEnumerable<string>)then.SameLengthAsParameter ?? Array.Empty<string>())
                        if (frames.FirstOrDefault(f => f.Name == name) is { SelectionMode: DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.GroupIdentifiers or DataAcquisitionMode.Text } first)
                        {
                            string At(string what, string gave) => operation.Name + " " + name + "/" + then.Name + " " + what + ": " + gave + (asked.Count > 0 ? "  [" + string.Join(" / ", asked.Where(a => !a.StartsWith("Does the top row"))) .Replace("\r\n", " ") + "]" : "");
                            foreach (var (what, from, to, shift, blank) in new (string, int, int, int, int[])[]
                            {
                                ("complete", 1, 7, 0, Array.Empty<int>()), ("complete, whole columns", 1, 12, 0, Array.Empty<int>()),
                                ("last value blank", 1, 7, 0, new[] { 16 }), ("last value blank, whole columns", 1, 12, 0, new[] { 16 }),
                                ("first value blank", 1, 7, 0, new[] { 11 }), ("first value blank, whole columns", 1, 12, 0, new[] { 11 }),
                                ("last group blank", 1, 7, 0, new[] { 6 }), ("last group blank, whole columns", 1, 12, 0, new[] { 6 }),
                                ("first group blank", 1, 7, 0, new[] { 1 }), ("both last blank, whole columns", 1, 12, 0, new[] { 6, 16 }), ("one row out", 1, 7, 1, Array.Empty<int>())
                            })
                            {
                                asked.Clear();
                                string taken = Taken(first, then, from, to, shift, blank);
                                string[] values = taken.Split(" | ")[^1].Split(',');
                                bool refused = values[0] == "refused", inPlace = !refused && values.Select((v, i) => v == (i < 6 && !blank.Contains(11 + i) ? (11 + i).ToString() : ".")).All(right => right);
                                // a selection that stops short of the others, by a blank cell at one of its ends, can be refused
                                bool canStop = operation.Name is not ("GroupSplit" or "Tabulate" or "FunnelPlot" or "ConditionalLogisticRegression");
                                if (!(what == "one row out" ? refused : inPlace || refused && canStop && blank.Length > 0)) wrong.Add(At(what, taken));
                                checks++;
                            }
                        }
            }
            foreach (string line in wrong) Console.WriteLine("      " + line);
            Check(wrong.Count == 0 && checks >= 187, $"columns that are matched to a column of groups stay in its rows or are refused ({checks} selections, {wrong.Count} wrong)");
            return Task.CompletedTask;
        });
    }

    /// <summary>
    /// Commands that take several columns in one selection, one of which starts with a blank cell: every cell stays in its row.
    /// </summary>
    static async Task TestFirstRowBlank(frmMain main)
    {
        await WithGrid(main, "First row blank", grid =>
        {
            List<string> asked = new();
            using var messages = AnswerMessages(main, asked);
            System.Globalization.CultureInfo invariant = System.Globalization.CultureInfo.InvariantCulture;
            double? narrow = null;
            string Ran(string operation, object[][] rows, Dictionary<string, object> answers, params string[] figures)
            {
                var view = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(grid, "workbookView");
                view.GetLock();
                try
                {
                    var sheet = view.ActiveWorksheet;
                    sheet.Cells.Clear();
                    sheet.Cells[0, 0].EntireColumn.ColumnWidth = narrow ?? 8.43;
                    for (int r = 0; r < rows.Length; r++)
                        for (int c = 0; c < rows[r].Length; c++)
                            if (rows[r][c] is string text) sheet.Cells[r, c].Value = text; else if (rows[r][c] != null) sheet.Cells[r, c].Value = Convert.ToDouble(rows[r][c], invariant);
                }
                finally { view.ReleaseLock(); }
                // the questions that clear an earlier selection would wait for the user
                List<FrameParameter> clearing = Questions(TemplateFactory.Operations[operation].Steps).OfType<FrameParameter>().Where(frame => frame.ShouldClearSelectionFirst).ToList();
                clearing.ForEach(frame => frame.ShouldClearSelectionFirst = false);
                try
                {
                    StepOutput output = ((ITemplateProcessor)new TemplateProcessor(new SavedRunHost(grid, answers))).Execute(TemplateFactory.Operations[operation], new ParameterBag());
                    List<string> said = new(), own = Questions(TemplateFactory.Operations[operation].Steps).OfType<FrameParameter>().Where(frame => frame.Data != null).Select(frame => frame.Name).ToList();
                    foreach (string name in figures)
                        said.Add(name + " " + (output.ParameterBag.ContainsKey(name) ? Convert.ToString(output.ParameterBag[name].AsObject, invariant) : "(none)"));
                    if (figures.Length == 0 && !output.ParameterBag.Keys.Any(name => output.ParameterBag[name].AsObject is DataFrame && !answers.ContainsKey(name)))
                        said.Add(Told(output.ParameterBag));
                    foreach (string name in output.ParameterBag.Keys)
                        if (output.ParameterBag[name].AsObject is DataFrame frame && !answers.ContainsKey(name) && !own.Contains(name))
                            said.Add(name + ": " + string.Join(" | ", frame.Variables.Select(v => v.Title + " " + string.Join(",", Enumerable.Range(0, v.Length).Select(i =>
                                v.DataAsObject(i) switch { null => ".", double d when d == StatsDirect.Numerics.Constant.MISSING => ".", double d => d.ToString("R", invariant), var o => "'" + o + "'" })))));
                    return string.Join("; ", said);
                }
                catch (Exception ex) { return "refused: " + ex.GetBaseException().Message; }
                finally { clearing.ForEach(frame => frame.ShouldClearSelectionFirst = true); }
            }
            string Told(ParameterBag bag) => string.Join(" ", bag.Keys.Where(name => !name.Contains('/')).Select(name => name + "=" + (bag[name].AsObject switch
            {
                IEnumerable<ParameterBag> rows => "[" + string.Join(", ", rows.Select(Told)) + "]", DataFrame => "", var value => Convert.ToString(value, invariant)
            })));
            static IEnumerable<Parameter> Questions(IEnumerable<Step> steps) => steps.SelectMany(step => step switch
            {
                ParametersStep asks => asks.Parameters,
                TestStep test => Questions(test.TrueSteps).Concat(Questions(test.FalseSteps)),
                _ => Enumerable.Empty<Parameter>()
            });
            object[] R(params object[] cells) => cells;
            void Right(string gave, string right, string label) => Check(gave == right, "a blank first cell, " + label + ": " + gave + (gave == right ? "" : " in place of " + right));
            string Asked() { string all = string.Join(" / ", asked); asked.Clear(); return all; }

            // a transformed column stands beside the column that it comes from, and ends with it where another column of the sheet is longer
            object[][] Column(params object[] numbers) => new[] { R("x", "id") }.Concat(numbers.Select((v, i) => R(v, "p" + i))).ToArray();
            object[][] column = Column(null, 5, 0.25, 9, null, 2, null, null), share = Column(null, 0.5, 0.25, 0.9, null, 0.2, null, null);
            foreach (var (operation, more) in new (string, Dictionary<string, object>)[]
            {
                ("TransformLog", new() { ["c"] = 0.0 }), ("TransformLog10", new() { ["c"] = 0.0 }), ("TransformLogit", new() { ["discrete"] = "proportion" }), ("TransformProbit", new() { ["discrete"] = "proportion" }), ("TransformAngular", new() { ["discrete"] = "proportion" }),
                ("TransformZSD", new()), ("TransformECDF", new()), ("TransformCumulate", new()), ("Rank", new() { ["tie-correction"] = "1" }), ("Normal", new() { ["method"] = "vdW" }), ("Standardize", new() { ["mode"] = "msd" }), ("LadderPowers", new() { ["c"] = 0.0 })
            })
            {
                object[][] rows = operation is "TransformLogit" or "TransformProbit" or "TransformAngular" ? share : column;
                string blank = Ran(operation, rows, new(more) { ["data"] = "A1:A9" }), without = Ran(operation, rows.Where((_, i) => i != 1).ToArray(), new(more) { ["data"] = "A1:A6" });
                Right(blank, System.Text.RegularExpressions.Regex.Replace(without, "(?<=^output: [^|]*|[|] [^|]*) (?=[^ |]*( [|]|$))", " .,") + Asked(), operation);
            }
            object[][] grouped = { R("Group", "x", "y"), R("p", null, 1), R("q", 2, 2), R("p", 3, 3), R("q", 4, 4), R("p", 5, null) };
            Right(Ran("GroupSplit", grouped, new() { ["gids"] = "A1:A6", ["data"] = "B1:C6" }) + Asked().Replace("Does the top row of your selection contain titles?", ""),
                "output: x~Group=p .,3,5 | y~Group=p 1,3,. | x~Group=q 2,4 | y~Group=q 2,4", "split by group");
            Right(Ran("Sort", grouped, new() { ["data"] = "C1:C6", ["sort"] = "desc", ["link"] = true, ["linkdata"] = "B1:B6" }) + Asked(), "output: Sort: y (by x) 4,3,2", "sorted by another column");
            Right(Ran("Detabulate", new[] { R("a", "b"), R(2, null), R(1, 3), R(null, 1) }, new() { ["data"] = "A1:B4" }) + Asked(), "output: Row Category 1,1,2,2,2,2,3 | Column Category 1,1,1,2,2,2,2", "a table");
            // the heading of the second column is blank, and the first column is shorter
            Right(Ran("Detabulate", new[] { R("Count", null), R(1, 4), R(2, 5), R(null, 6) }, new() { ["data"] = "A1:B4" }) + Asked(),
                Ran("Detabulate", new[] { R("Count", "Other"), R(1, 4), R(2, 5), R(null, 6) }, new() { ["data"] = "A1:B4" }), "a table with a blank heading");
            // a second preference that is not given is the first one again
            Dictionary<string, object> places = new() { ["seed"] = 5, ["capacities"] = "A1:A4", ["preferences"] = "B1:C5" };
            object[][] Choices(object second) => new[] { R("Places", "First", "Second"), R(1, 2, second), R(2, 1, 2), R(1, 3, 1), R(null, 2, 3) };
            Right(Ran("Preferences", Choices(null), places) + Asked(), Ran("Preferences", Choices(2), places), "preferences");
            // child growth: the first child was not measured, and one has no age. The z of each other child is that of the same child without them.
            object[][] children = { R("Height", "Age", "Sex", "Notes"), R(null, 5, "1", "p"), R(110, 5, "1", "q"), R(120, 7, "0", "r"), R(130, null, "1", "s"), R(135, 9.5, "0", "t"), R(null, null, null, "u"), R(null, null, null, "v") };
            string Growth(object[][] rows, int last) => Ran("ChildGrowth", rows, new()
            {
                ["standardisation"] = "standing-height|age|cdc2000,uk1990", ["standard"] = "uk1990", ["age-unit"] = "year", ["sex-coding"] = "f0m1", ["z-correction"] = "all", ["include-centiles"] = false,
                ["measure"] = "A1:A" + last, ["x"] = "B1:B" + last, ["sex"] = "C1:C" + last
            });
            string grown = Growth(children, 8) + Asked(), alone = Growth(new[] { children[0], children[2], children[3], children[5] }, 4) + Asked();
            string[] every = grown.Split("height")[^1].Trim().Split(','), few = alone.Split("height")[^1].Trim().Split(',');
            Right(string.Join(",", every.Where((_, i) => i is 1 or 2 or 4)) + " of " + every.Length + " with " + every.Count(z => z == "."), string.Join(",", few) + " of 5 with 2", "child growth");
            object[][] table = { R("a", "b", "c"), R(12, null, 7), R(5, 9, 8), R(3, 4, 11), R(6, 2, null) };
            Dictionary<string, object> chi = new() { ["data"] = "A1:C5", ["cco"] = 0.95, ["doExact"] = false, ["show_pc"] = false, ["xp"] = false, ["cs"] = false, ["xs"] = false, ["specify_scores"] = false, ["doMonteCarlo"] = false };
            // the names of groups are the texts that the cells show, whatever the width of their column
            foreach (double width in new[] { 8.43, 4, 1 })
                foreach (var (one, other) in new (double, double)[] { (1234567, 1234568), (0.123456, 0.123457), (12345678901, 12345678902) })
                {
                    narrow = width;
                    Right(Ran("GroupSplit", new[] { R("Code", "x"), R(one, 1), R(other, 2), R(one, 3), R(other, 4) }, new() { ["gids"] = "A1:A5", ["data"] = "B1:B5" }),
                        FormattableString.Invariant($"output: x~Code={one} 1,3 | x~Code={other} 2,4"), FormattableString.Invariant($"Split by group, codes in a column {width} wide"));
                }
            narrow = null;
            Right(Ran("ExactChiRbyC", table, chi) + Asked(), "refused: Invalid data", "an r by c table");
            // the same with the empty cells below the data, as where whole columns are selected and another column of the sheet is longer
            object[][] Longer(object[][] rows, int columns) => rows.Concat(Enumerable.Range(0, 4).Select(i => new object[columns])).Append(Enumerable.Repeat((object)null, columns + 1).Append("a note").ToArray()).ToArray();
            string Titles(string said) => said.Replace("Does the top row of your selection contain titles?", "");
            object[][] full = { R("a", "b", "c"), R(12, 6, 7), R(5, 9, 8), R(3, 4, 11), R(6, 2, 5) };
            Dictionary<string, object> Asks(Dictionary<string, object> answers, int from, int to) => answers.ToDictionary(p => p.Key, p => p.Value is string cells && cells.Contains(':') ? cells.Replace(from.ToString(invariant), to.ToString(invariant)) : p.Value);
            foreach (var (operation, rows, columns, last, answers) in new (string, object[][], int, int, Dictionary<string, object>)[]
            {
                ("GroupSplit", grouped, 3, 6, new() { ["gids"] = "A1:A6", ["data"] = "B1:C6" }),
                ("Sort", grouped, 3, 6, new() { ["data"] = "C1:C6", ["sort"] = "desc", ["link"] = true, ["linkdata"] = "B1:B6" }),
                ("Detabulate", new[] { R("a", "b"), R(2, null), R(1, 3), R(null, 1) }, 2, 4, new() { ["data"] = "A1:B4" }),
                ("Preferences", Choices(null), 3, 5, places),
                ("ExactChiRbyC", full, 3, 5, chi),
            })
            {
                string exact = Titles(Ran(operation, rows, answers) + Asked()), longer = Titles(Ran(operation, Longer(rows, columns), Asks(answers, last, last + 5)) + Asked());
                Right(longer, exact, operation + " with empty cells below the data");
            }
            return Task.CompletedTask;
        });
    }
}

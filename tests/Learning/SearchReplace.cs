using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;

partial class Program
{
    static dynamic Commands(object view) => view.GetType().GetProperty("ActiveCommandManager").GetValue(view);

    /// <summary>
    /// Search and Replace (advanced) on a worksheet, from the selection to the cells that it writes: only the cells that match may change. Earlier
    /// versions cleared the selected columns and wrote the values that they had read from row 1 on, so that a selection of a part of a column
    /// lost the rest of it, rows moved past hidden ones, formulas became values and numbers became the text that their cells showed.
    /// </summary>
    static async Task TestSearchAndReplace(frmMain main)
    {
        await WithGrid(main, "Search and replace", grid =>
        {
            var view = (SpreadsheetGear.Windows.Forms.WorkbookView)Field(grid, "workbookView");
            T On<T>(Func<SpreadsheetGear.IWorksheet, T> what)
            {
                view.GetLock();
                try { return what(view.ActiveWorksheet); }
                finally { view.ReleaseLock(); }
            }
            string Cells(string address) => On(sheet => string.Join(" ", sheet.Cells[address].Cast<SpreadsheetGear.IRange>()
                .Select(c => (c.HasFormula ? "=" : "") + (c.Value switch { null => ".", string text => "'" + text + "'", double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture), object other => other.ToString() }))));
            void Fresh() => On(sheet =>
            {
                sheet.Cells.Clear();
                sheet.Cells["1:20"].EntireRow.Hidden = false;
                object[] score = { "Score", 5, -9, 7, "n/a", null, -9, 12.3456789, 3, -9, 8 }, answer = { "Answer", "yes", "no", "Yes", null, "no", "12", "maybe", "no", "yes", "no" };
                for (int r = 0; r < score.Length; r++)
                {
                    if (score[r] is string words) sheet.Cells[r, 0].Value = words; else if (score[r] != null) sheet.Cells[r, 0].Value = Convert.ToDouble(score[r]);
                    if (r > 0) sheet.Cells[r, 1].Formula = "=N(A" + (r + 1) + ")*2"; else sheet.Cells[r, 1].Value = "Double";
                    if (answer[r] != null) sheet.Cells[r, 2].Value = (string)answer[r];
                }
                sheet.Cells["A2:A11"].NumberFormat = "0.00";
                sheet.Cells["C2:C11"].NumberFormat = "@";
                sheet.Cells["C7"].Value = "12";
                return 0;
            });
            string Search(string address, string type, string rule, string expression, string action, string replacement = null)
            {
                var host = new SavedRunHost(grid, new Dictionary<string, object>
                {
                    ["search-type"] = type, ["search-rule"] = rule, ["search-expression"] = expression, ["action"] = action, ["replace-expression"] = replacement, ["data"] = address
                }) { Writes = true };
                ((ITemplateProcessor)new TemplateProcessor(host)).Execute(TemplateFactory.Operations["SearchAndReplaceAdvanced"], new ParameterBag());
                return Cells("A1:A12");
            }
            const string before = "'Score' 5 -9 7 'n/a' . -9 12.3456789 3 -9 8 .";
            List<string> wrong = new();
            void Right(string gave, string right, string label)
            {
                if (gave == right) Check(true, "search and replace, " + label + ": " + gave);
                else wrong.Add(label + ": " + gave + " in place of " + right);
            }

            Fresh();
            Right(Cells("A1:A12"), before, "the column before");
            Right(Search("A4:A8", "numeric", "lt", "0", "replace-value", "99"), "'Score' 5 -9 7 'n/a' . 99 12.3456789 3 -9 8 .", "a part of a column");
            Right(Cells("B1:B11"), "'Double' =10 =-18 =14 =0 =0 =198 =24.6913578 =6 =-18 =16", "the formulas beside it");
            On(sheet => { Commands(view).Undo(); return 0; });
            Right(Cells("A1:A12"), before, "undone");
            On(sheet => { Commands(view).Redo(); return 0; });
            Right(Cells("A7"), "99", "done again");

            Fresh();
            Right(Search("A1:A11", "numeric", "equal", "-9", "replace-expression", "X+100"), "'Score' 5 91 7 'n/a' . 91 12.3456789 3 91 8 .", "a whole column with its heading");
            Fresh();
            On(sheet => sheet.Cells["A7"].EntireRow.Hidden = true);
            Right(Search("A1:A11", "numeric", "lt", "0", "replace-value", "0"), "'Score' 5 0 7 'n/a' . -9 12.3456789 3 0 8 .", "a hidden row stays");
            Fresh();
            Right(Search("A2:A11", "numeric", "lt", "0", "delete-cells"), "'Score' 5 7 'n/a' . 12.3456789 3 8 . . . .", "the cells deleted");
            Fresh();
            Right(Search("A3:A8", "numeric", "lt", "0", "delete-cells"), "'Score' 5 7 'n/a' . 12.3456789 . . 3 -9 8 .", "the cells deleted in a part of a column");
            Fresh();
            Search("A2:A11,C2:C11", "text", "blank", null, "delete-rows");
            Right(Cells("A1:A12") + " | " + Cells("C1:C12"), "'Score' 5 -9 7 -9 12.3456789 3 -9 8 . . . | 'Answer' 'yes' 'no' 'Yes' '12' 'maybe' 'no' 'yes' 'no' . . .", "rows with a blank cell deleted, all numbers whole");
            Fresh();
            Search("C2:C11", "text", "equal", "no", "replace-value", "low");
            Right(Cells("C1:C12"), "'Answer' 'yes' 'low' 'Yes' . 'low' '12' 'maybe' 'low' 'yes' 'low' .", "words replaced by a word");
            Search("C2:C11", "text", "equal", "low", "replace-value", "2.5");
            Right(Cells("C1:C12"), "'Answer' 'yes' 2.5 'Yes' . 2.5 '12' 'maybe' 2.5 'yes' 2.5 .", "words replaced by a number");
            Search("C2:C11", "text", "blank", null, "replace-value", "\"none\"");
            Search("C2:C11", "text", "equal", "maybe", "replace-value", "");
            Right(Cells("C1:C12"), "'Answer' 'yes' 2.5 'Yes' 'none' 2.5 '12' . 2.5 'yes' 2.5 .", "a blank cell filled and a word taken out");
            Fresh();
            Search("B2:B11", "numeric", "match", "X>12 AND X<20", "replace-value", "1");
            Right(Cells("B1:B11"), "'Double' =10 =-18 1 =0 =0 =-18 =24.6913578 =6 =-18 1", "formulas that do not match stay formulas");
            Fresh();
            Right(Search("A1:A11", "numeric", "gt", "1000", "replace-value", "0"), before, "nothing found");

            foreach (string line in wrong) Console.WriteLine("WRONG " + line);

            // what may be typed: words to look for and words to put in their place are no expressions
            Operation operation = TemplateFactory.Operations["SearchAndReplaceAdvanced"];
            var questions = ((ParametersStep)operation.Steps[0]).Parameters;
            string Accepts(string name, string type, string rule, string action, string text)
            {
                var filled = new ParameterBag();
                foreach (var (key, value) in new[] { ("search-type", type), ("search-rule", rule), ("action", action), (name, text) }) filled.AddInput(key, value);
                Parameter question = questions.Single(q => q.Name == name);
                ITemplateProcessor processor = new TemplateProcessor(new SavedRunHost(grid, new Dictionary<string, object>()));
                foreach (Validator validator in question.Validators)
                    if ((!validator.HasTestIfTrueExpression || (bool)processor.Evaluate(validator.TestIfTrueExpression, filled))
                        && SdApplication.SoleInstance.Validate(validator, question, filled, question.ValidationFailMessage) != null)
                        return "no";
                return "yes";
            }
            string answers = string.Join(" ", Accepts("search-expression", "text", "equal", "count", "abc def"), Accepts("search-expression", "text", "match", "count", "abc def"),
                Accepts("search-expression", "numeric", "equal", "count", "abc"), Accepts("search-expression", "numeric", "equal", "count", "1.5"),
                Accepts("replace-expression", "text", "equal", "replace-value", "abc def"), Accepts("replace-expression", "text", "equal", "replace-expression", "abc def"),
                Accepts("replace-expression", "numeric", "equal", "replace-expression", "X*2"));
            Check(answers == "yes no no yes yes no yes", "words are accepted where no expression is asked for: " + answers);
            Check(wrong.Count == 0, "search and replace changes only the cells that match" + string.Concat(wrong.Select(w => "\n  " + w)));
            return Task.CompletedTask;
        });
    }
}

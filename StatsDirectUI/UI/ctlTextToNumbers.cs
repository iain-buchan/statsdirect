using System;
using System.Collections.Generic;
using System.Windows.Forms;

using StatsDirect.Numerics;
using StatsDirect.Utilities;
using StatsDirect.Data;
using StatsDirect.Templates;

namespace StatsDirect.UI
{
    public partial class ctlTextToNumbers : UserControl, IFillParameterBag
    {
        private readonly Dictionary<string, double> textsToNumbers = new();
        private DataFrame data;
        private readonly ParameterBag context;

        public ctlTextToNumbers(ParameterBag context)
        {
            this.context = context;
            InitializeComponent();
            FillFormFromOptions();
        }

        /// <returns>false if a code is not a number: the user has been told, and its cell is the current one.</returns>
        private bool FillOptionsFromForm()
        {
            textsToNumbers.Clear();
            for (int i = 0; i < gridNumbers.Rows.Count; i++)
            {
                string text = gridNumbers.Rows[i].Cells[0].Value.ToString();
                string typed = gridNumbers.Rows[i].Cells[1].Value?.ToString().Trim();
                if (string.IsNullOrEmpty(typed))
                    continue; // text without a code becomes a missing value
                double value = Parsing.Cdbl_Txt(typed);
                if (value == Constant.MISSING)
                {
                    gridNumbers.CurrentCell = gridNumbers.Rows[i].Cells[1];
                    SdApplication.SoleInstance.Error("\"" + typed + "\" is not a number. Enter a number as the code for \"" + text + "\".", "Text to Numbers");
                    return false;
                }
                textsToNumbers[text] = value;
            }
            return true;
        }

        private void FillFormFromOptions()
        {
            textsToNumbers.Clear();
            MakeTable(context, !chkIgnoreTitle.Checked);
            SortedDictionary<double, string> numbersToTexts = new();
            foreach (KeyValuePair<string, double> pair in textsToNumbers)
                numbersToTexts.Add(pair.Value, pair.Key);
            gridNumbers.Rows.Clear();
            if (numbersToTexts.Count == 0)
                return;
            gridNumbers.Rows.Add(numbersToTexts.Count);
            int row = 0;
            foreach (KeyValuePair<double, string> pair in numbersToTexts)
            {
                gridNumbers.Rows[row].Cells[0].Value = pair.Value;
                gridNumbers.Rows[row].Cells[1].Value = pair.Key.ToString();
                row++;
            }
            gridNumbers.CurrentCell = gridNumbers.Rows[0].Cells[1];
        }

        private void ProduceOutput(ParameterBag outputParameters)
        {
            DataFrame outputFrame = new();
            for (int c = 0; c < data.VariableCount; c++)
            {
                StringVariable v = (StringVariable)data.Variables[c];
                // a top row that is no heading is the first of the data
                int first = !chkIgnoreTitle.Checked && TopRowWasTakenAsHeading(v) ? 1 : 0;
                DoubleVariable outputVariable = new(v.Length + first, first == 1 ? null : v.Title);
                outputFrame.Variables.Add(outputVariable);
                if (first == 1)
                    outputVariable.Data[0] = Code(v.Title);
                for (int r = 0; r < v.Length; r++)
                    outputVariable.Data[r + first] = Code(v.Data[r]);
            }
            outputParameters.AddOutput("output", outputFrame);
        }

        private double Code(string text) => textsToNumbers.TryGetValue(text, out double value) ? value : Constant.MISSING;

        private static bool TopRowWasTakenAsHeading(StringVariable v) => v.Origin is WorksheetOrigin { HasTitle: true } && !string.IsNullOrEmpty(v.Title);

        private void MakeTable(ParameterBag parameters, bool useTitle)
        {
            data = parameters["data"].AsDataFrame;
            int nextValue = 1;
            for (int c = 0; c < data.VariableCount; c++)
            {
                StringVariable v = (StringVariable)data.Variables[c];
                // get text codes and assign number codes
                if (useTitle && TopRowWasTakenAsHeading(v))
                    MaybeAssignCode(v.Title, ref nextValue);
                foreach (string tmp in v.Data)
                    MaybeAssignCode(tmp, ref nextValue);
            }
        }

        private void MaybeAssignCode(string tmp, ref int nextValue)
        {
            if (!Formatting.ASTERISK.Equals(tmp) && !string.IsNullOrEmpty(tmp))
                if (!textsToNumbers.ContainsKey(tmp))
                    textsToNumbers.Add(tmp, nextValue++);
        }

        public Control Fill(ParameterBag outputParameters, bool doValidation)
        {
            if (!FillOptionsFromForm())
                return gridNumbers;
            ProduceOutput(outputParameters);
            return null;
        }

        private void chkIgnoreTitle_CheckedChanged(object sender, EventArgs e)
        {
            FillFormFromOptions();
        }
    }
}

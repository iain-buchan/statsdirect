using System;
using System.Linq;
using System.Windows.Forms;

using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;

namespace StatsDirect.UI
{
    public partial class ctlExtraction : UserControl, IFillParameterBag
    {
        private static bool EXT_KEEPROW;
        private static string EXT_EXPRESSION = "X1=";

        readonly ExtractionOptions options;

        public ctlExtraction(ExtractionOptions options)
        {
            this.options = options;
            InitializeComponent();
            FillControlFromOptions();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="count"></param>
        /// <param name="outputParameters"></param>
        /// <returns>A Control to select for user correction if there was an input error, null otherwise.</returns>
        private Control Extract(bool count, ParameterBag outputParameters)
        {
            int cols = options.IdentifiersFrame.VariableCount;
            string dtitle = options.Title;

            string expression = txtExpression.Text.Trim();
            if (0 == expression.Length)
                return txtExpression;
  
            bool ok = false;
            for (int k = 0; k < cols; k++)
            {
                if (expression.Contains("X" + (k + 1).ToString()))
                {
                    ok = true;
                    break;
                }
            }
            if (!ok || "X1=".Equals(expression))
            {
                SdApplication.SoleInstance.Error("Invalid expression, you must enter an expression such as X1>0 or X1=1 etc.", "Extract variable");
                return txtExpression;
            }

            DoubleVariable inputVariable = options.DataFrame.Variables[0] as DoubleVariable;
            int rows = inputVariable.Length;
  
            bool[] taken;
            int undecided;
            try
            {
                taken = SubsetRule.Rows(inputVariable, options.IdentifiersFrame, expression, out undecided);
            }
            catch (Exception ex)
            {
                // a rule that is not complete, or that names a column that was not selected
                SdApplication.SoleInstance.Error("Invalid expression. " + ex.Message, "Extract variable");
                return txtExpression;
            }
            int matches = taken.Count(row => row);
            if (!count)
            {
                bool inPlace = chkKeepRowPositions.Checked;
                double[] extracted = inPlace ? Enumerable.Repeat(Constant.MISSING, rows).ToArray() : new double[matches];
                for (int n = 0, next = 0; n < rows; n++)
                    if (taken[n])
                        extracted[inPlace ? n : next++] = inputVariable.Data[n];
                DataFrame outputFrame = new();
                outputFrame.Variables.Add(new DoubleVariable(extracted, dtitle + " {" + SubsetRule.WithTitles(expression, options.IdentifiersFrame) + "}"));
                outputParameters.AddOutput("extracted", outputFrame);
            }
            else
            {
                lblMessage.Text = matches + " data points out of " + rows + " match your expression." + (undecided == 0 ? string.Empty
                    : undecided == 1 ? " One is left out for a blank identifier." : " " + undecided + " are left out for blank identifiers.");
            }
            return null;
        }

        private void FillControlFromOptions()
        {
            chkKeepRowPositions.Checked = EXT_KEEPROW;
            txtExpression.Text = EXT_EXPRESSION;
            lblIdentifiers.Text = options.IdentifierNames;
        }

        private Control FillOptionsFromControl(ParameterBag outputParameters)
        {
            EXT_KEEPROW = chkKeepRowPositions.Checked;
            EXT_EXPRESSION = txtExpression.Text;
            return Extract(false, outputParameters);
        }

        private void cmdCount_Click(object sender, EventArgs e)
        {
            Control errorControl = Extract(true, null);
            if (null != errorControl)
            {
                errorControl.Focus();
            }
        }

        public Control Fill(ParameterBag outputParameters, bool doValidation)
        {
            return FillOptionsFromControl(outputParameters);
        }
    }
}

using System;
using System.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Expressions;
using StatsDirect.Templates;

namespace StatsDirect.UI
{
    public partial class ctlFindAndReplaceData : UserControl, IFillParameterBag
    {
        private static string FIND_EXPRESSION = string.Empty;
        private static string REPLACE_EXPRESSION = string.Empty;

        private readonly ExtractionOptions options;

        public ctlFindAndReplaceData(ExtractionOptions options)
        {
            this.options = options;
            InitializeComponent();
            FillControlFromOptions();
        }

        private Control Extract(ParameterBag outputParameters)
        {
            string searchExpression = txtExpression.Text.Trim();
            if (0 == searchExpression.Length)
                return txtExpression;
            string replaceExpression = txtReplace.Text.Trim();
            if (0 == replaceExpression.Length)
                return txtReplace;
            DataType[] oneDouble = { DataType.Double };
            Calcit finder, replacer;
            Control box = txtExpression;
            try
            {
                finder = new(searchExpression, oneDouble, false);
                box = txtReplace;
                replacer = new(replaceExpression, oneDouble, false);
            }
            catch (Exception ex)
            {
                // an expression that is not complete, or that names more than the one value X
                SdApplication.SoleInstance.Error("Invalid expression. " + ex.Message, "Extract variable");
                return box;
            }

            using (new WaitCursor())
            {
                outputParameters.AddOutput("extracted", SubsetRule.Replace(options.DataFrame, finder, replacer));
                return null;
            }
        }

        private void FillControlFromOptions()
        {
            txtExpression.Text = FIND_EXPRESSION;
            txtReplace.Text = REPLACE_EXPRESSION;
        }

        private Control FillOptionsFromControl(ParameterBag outputParameters)
        {
            FIND_EXPRESSION = txtExpression.Text;
            REPLACE_EXPRESSION = txtReplace.Text;
            return Extract(outputParameters);
        }

        public Control Fill(ParameterBag outputParameters, bool doValidation)
        {
            return FillOptionsFromControl(outputParameters);
        }
    }
}

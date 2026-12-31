using System;
using System.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Expressions;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.Utilities;

namespace StatsDirect.UI
{
    public partial class ctlConvertUnits : IFillParameterBag
    {
        private string lastCalculationAsString;

        public ctlConvertUnits()
        {
            InitializeComponent();
            SetupConversions();
        }

        private void SetupConversions()
        {
            object[] conversions = {
                new Conversion("X*76", "CM of Mercury (0\u00B0C)", "Atmospheres to CM of Mercury (0\u00B0C)"),
                new Conversion("X*29.9212556", "Inches of Mercury (32\u00B0F)", "Atmospheres to Inches of Mercury (32\u00B0F)"),
                new Conversion("X*2116.21662", "Pounds/sq ft", "Atmospheres to Pounds/sq ft"),
                new Conversion("X*14.6959488", "Pounds/sq in", "Atmospheres to Pounds/sq in"),
                new Conversion("X*42", "Gallon (US)", "Barrels, oil to Gallon (US)"),
                new Conversion("X*0.158987295", "Meter\u00B3", "Barrels (API) to Meter\u00B3"),
                new Conversion("X*1054.68", "Joule", "BTU (15.56\u00B0C) to Joule"),
                new Conversion("X*0.0235808867", "Horsepower", "BTU/Minute to Horsepower"),
                new Conversion("X*4.19002", "Joule", "Calories (mean) to Joule"),
                new Conversion("X*0.393700787", "Inches", "Centimetres to Inches"),
                new Conversion("X*0.0610237441", "Cubic inches", "Cubic centimetres to Cubic inches"),
                new Conversion("X*0.000219969248", "Gallons (British)", "Cubic Centimetres to Gallons (British)"),
                new Conversion("X*0.000264172052", "Gallons (US)", "Cubic Centimetres to Gallons (US)"),
                new Conversion("X*0.037037037", "Cubic Yards (US)", "Cubic Feet to Cubic Yards (US)"),
                new Conversion("X*6.22883546", "Gallons (British)", "Cubic Feet to Gallons (British)"),
                new Conversion("X*7.48051948", "Gallons (US)", "Cubic Feet to Gallons (US)"),
                new Conversion("X*28.3168466", "Litres", "Cubic Feet to Litres"),
                new Conversion("X*16.387064", "Cubic Cm", "Cubic Inches to Cubic Cm"),
                new Conversion("X*35.3146667", "Cubic Feet", "Cubic Meters to Cubic Feet"),
                new Conversion("X*219.969248", "Gallons (British)", "Cubic Meters to Gallons (British)"),
                new Conversion("X*264.172052", "Gallons (US)", "Cubic Meters to Gallons (US)"),
                new Conversion("(X-32)/1.8", "Degrees (C)", "Degrees (F) to Degrees (C)"),
                new Conversion("(X*1.8)+32", "Degrees (F)", "Degrees (C) to Degrees (F)"),
                new Conversion("X*0.3048", "Meters", "Feet to Meters"),
                new Conversion("X*0.882646476", "Inches of Mercury (32\u00B0F)", "Feet of Water (39.2\u00B0F) to Inches of Mercury (32\u00B0F)"),
                new Conversion("X*62.4262288", "Pounds/sq ft", "Feet of Water (39.2\u00B0F) to Pounds/sq ft"),
                new Conversion("X*0.018288", "Kilometres/hour", "Feet/minute to Kilometres/hour"),
                new Conversion("X*0.00508", "Meters/second", "Feet/minute to Meters/second"),
                new Conversion("X*0.160543653", "Cubic Ft", "Gallons (British) to Cubic Ft"),
                new Conversion("X*1.20094993", "Gallons(US)", "Gallons (British) to Gallons(US)"),
                new Conversion("X*4.54609", "Litres", "Gallons (British) to Litres"),
                new Conversion("X*0.133680556", "Cubic Ft", "Gallons (US) to Cubic Ft"),
                new Conversion("X*0.832674185", "Gallons(British)", "Gallons (US) to Gallons(British)"),
                new Conversion("X*3.78541178", "Litres", "Gallons (US) to Litres"),
                new Conversion("X*0.0352739619", "Ounces", "Grams to Ounces"),
                new Conversion("X*1.01386967", "Cheval-Vapeur", "Horsepower to Cheval-Vapeur"),
                new Conversion("X*745.699872", "Watts", "Horsepower to Watts"),
                new Conversion("X*2.54", "Centimetres", "Inches to Centimetres"),
                new Conversion("X*0.0334210574", "Atmospheres", "Inches of Mercury (32\u00B0F) to Atmospheres"),
                new Conversion("X*2.20462262", "Pounds", "Kilograms to Pounds"),
                new Conversion("X*3280.8399", "Feet", "Kilometres to Feet"),
                new Conversion("X*0.621371192", "Miles", "Kilometres to Miles"),
                new Conversion("X*56.8690272", "BTU/Minute", "Kilowatts to BTU/Minute"),
                new Conversion("X*0.0353146667", "Cubic Feet", "Litres to Cubic Feet"),
                new Conversion("X*0.219969248", "Gallons (British)", "Litres to Gallons (British)"),
                new Conversion("X*0.264172052", "Gallons (US)", "Litres to Gallons (US)"),
                new Conversion("X*3.2808399", "Feet", "Meters to Feet"),
                new Conversion("X*5280", "Feet", "Miles to Feet"),
                new Conversion("X*1.609344", "Kilometres", "Miles to Kilometres"),
                new Conversion("X*320", "Rods", "Miles to Rods"),
                new Conversion("X*6076.11549", "Feet", "Miles (nautical) to Feet"),
                new Conversion("X*0.0351950797", "Ounces (Fluid-British)", "Millilitres to Ounces (Fluid-British)"),
                new Conversion("X*0.0338140227", "Ounces (Fluid-US)", "Millilitres to Ounces (Fluid-US)"),
                new Conversion("X*0.0393700787", "Inches", "Millimetres to Inches"),
                new Conversion("X*28.3495231", "Grams", "Ounces to Grams"),
                new Conversion("X*28.4130625", "Cubic centimetres", "Ounces (British) to Cubic centimetres"),
                new Conversion("X*29.5735296", "Cubic centimetres", "Ounces (US) to Cubic centimetres"),
                new Conversion("X*453.59237", "Grams", "Pounds to Grams"),
                new Conversion("X*0.000472541416", "Atmospheres", "Pounds/sq ft to Atmospheres"),
                new Conversion("X*0.0680459639", "Atmospheres", "Pounds/sq in to Atmospheres"),
                new Conversion("X*2.03602068", "Inches of Mercury (32\u00B0F)", "Pounds/sq in to Inches of Mercury (32\u00B0F)"),
                new Conversion("X*1136.5225", "Cubic centimetres", "Quarts (British) to Cubic centimetres"),
                new Conversion("X*946.352946", "Cubic centimetres", "Quarts (US) to Cubic centimetres"),
                new Conversion("X*1016.04691", "Kilograms", "Tons (long) to Kilograms"),
                new Conversion("X*2240", "Pounds", "Tons (long) to Pounds"),
                new Conversion("X*1.01604691", "Tons (metric)", "Tons (long) to Tons (metric)"),
                new Conversion("X*1.12", "Tons (short)", "Tons (long) to Tons (short)"),
                new Conversion("X*91.44", "Centimetres", "Yards to Centimetres")
            };
            cboConversion.Items.AddRange(conversions);
        }

        private void Calc_Click(object sender, EventArgs e)
        {
            Calculate();
        }

        private void DoubleClickTextbox(object sender, EventArgs e)
        {
            Calculate();
        }

        private void edpdf_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (e.KeyChar == 13)
            {
                e.Handled = true;
                Calculate();
            }
        }

        private void Calculate()
        {
            double from = Parsing.Cdbl_Txt(txtFrom.Text);
            if (Constant.MISSING == from)
                txtTo.Text = Formatting.ASTERISK;
            else
            {
                if (cboConversion.SelectedItem is not Conversion conversion)
                    return; // no conversion chosen yet
                try
                {
                    // the built-in conversions are written with a decimal point: read them so whatever the regional settings
                    Calcit c = new(conversion.Expression, new[] { DataType.Double }, false, true);
                    double[] x = new double[1];
                    x[0] = from;
                    txtTo.Text = c.Evaluate<object>(x).ToString();
                    lastCalculationAsString = txtFrom.Text + " as " + conversion.ResultUnit + " = " + txtTo.Text;
                }
                catch (Exception)
                {
                    // an error here used to reach the application's handler for unhandled errors, which closes the program
                    txtTo.Text = Formatting.ASTERISK;
                }
            }
        }

        public Control Fill(ParameterBag outputParameters, bool doValidation)
        {
            outputParameters.AddOutput("gr", lastCalculationAsString);
            return null;
        }
    }
}
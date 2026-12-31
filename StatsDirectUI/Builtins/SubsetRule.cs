using System.Text.RegularExpressions;
using StatsDirect.Data;
using StatsDirect.Numerics;

namespace StatsDirect.Builtins
{
    /// <summary>
    /// The rule by which Extract takes readings of a column by what stands beside them in columns of identifiers: X1=1 and X2>25, where X1 is the
    /// first of those columns. With several columns of data the rule is about the values themselves, X&lt;0, and they are replaced.
    /// </summary>
    public static class SubsetRule
    {
        /// <summary>
        /// The rows that the rule takes. A blank cell is not a number that can be less than 50 or other than 50: a row is left out if whether the
        /// rule holds for it depends on a cell that is blank. So is a row without a reading.
        /// </summary>
        /// <param name="undecided">On return, how many rows with a reading are left out for a blank identifier.</param>
        public static bool[] Rows(DoubleVariable readings, DataFrame identifiers, string rule, out int undecided)
        {
            Calcit calcit = Calcit.Rule(rule, identifiers.VariableCount);
            bool[] taken = new bool[readings.Length];
            double[] row = new double[identifiers.VariableCount];
            undecided = 0;
            for (int n = 0; n < taken.Length; n++)
            {
                if (readings.Data[n] == Constant.MISSING)
                    continue;
                for (int j = 0; j < row.Length; j++)
                {
                    // a column ends with its last number
                    double[] column = ((DoubleVariable)identifiers.Variables[j]).Data;
                    row[j] = n < column.Length ? column[n] : Constant.MISSING;
                }
                bool? holds = calcit.Holds(row);
                taken[n] = holds == true;
                if (holds == null)
                    undecided++;
            }
            return taken;
        }

        /// <summary>The columns with another value, or a blank cell for "", in place of each one for which the rule holds. All others are kept.</summary>
        public static DataFrame Replace(DataFrame data, Calcit rule, Calcit replacement)
        {
            DataFrame replaced = new();
            double[] x = new double[1];
            foreach (IVariable variable in data.Variables)
            {
                double[] values = ((DoubleVariable)variable).Data;
                object[] column = new object[values.Length];
                for (int n = 0; n < values.Length; n++)
                {
                    if (values[n] == Constant.MISSING)
                        continue;
                    x[0] = values[n];
                    object value = rule.Evaluate<bool>(x) ? replacement.Evaluate<object>(x) : values[n];
                    column[n] = value is string { Length: 0 } ? null : value;
                }
                replaced.Variables.Add(new VariantVariable(column, variable.Title));
            }
            return replaced;
        }

        /// <summary>The rule with the titles of the identifiers in place of X1, X2 and so on.</summary>
        public static string WithTitles(string rule, DataFrame identifiers) => Regex.Replace(rule, @"X(\d+)",
            name => int.TryParse(name.Groups[1].Value, out int j) && j >= 1 && j <= identifiers.VariableCount ? identifiers.Variables[j - 1].Title : name.Value);
    }
}

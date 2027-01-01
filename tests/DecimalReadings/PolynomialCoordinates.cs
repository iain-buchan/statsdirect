using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;

/// <summary>Polynomial fits, saved values and predictions on calendar and clock axes.</summary>
internal static class PolynomialCoordinates
{
    private static DataFrame Frame(double[] data, string title)
    {
        DataFrame frame = new();
        frame.Variables.Add(new DoubleVariable(data, title));
        return frame;
    }

    public static void Run(Action<bool, string> check)
    {
        Host host = new(1, 0, false, false);
        double[] response = [-10, 9, -2, 9, 13, 7, 22, 30, -1, 32];

        // Reference values from rational least squares on the exact binary64 readings.
        // For Z with columns 1, t, ..., t^degree, t = (x - origin) * units, solve
        // (Z'Z)b = Z'y. At row v the variance of the fitted mean is
        // v (Z'Z)^-1 v' times RSS / residual df. The hourly t need not be integers.
        // Upper F probabilities and 97.5% t quantiles were calculated in R.
        void Verify(int degree, double origin, double units, double rss, double probability,
                    double leading, double first, double fifth, double last, double fifthSE,
                    double midpoint, double midpointSE, double critical)
        {
            double[] readings = Enumerable.Range(1, response.Length).Select(i => origin + i / units).ToArray();
            foreach (bool reverse in new[] { false, true })
            {
                string label = $"Polynomial degree {degree}, origin {origin}, units {units}, reversed {reverse}";
                void Near(double actual, double expected, string name) =>
                    check(Math.Abs(actual - expected) <= 1e-9 * Math.Max(1, Math.Abs(expected)),
                          $"{label}, {name}: expected {expected:R}, got {actual:R}");

                ParameterBag inputs = new();
                inputs.AddInput("degree", degree.ToString(System.Globalization.CultureInfo.InvariantCulture));
                inputs.AddInput("x", Frame(reverse ? readings.Reverse().ToArray() : readings.ToArray(), "x"));
                inputs.AddInput("y", Frame(reverse ? response.Reverse().ToArray() : response.ToArray(), "y"));
                ParameterBag fit = Regress.RptPolynomialRegression(inputs).ParameterBag;
                fit.AddInput("ci", .95);
                ParameterBag analysis = Regress.RptMultipleLinearRegressionAnova(host, fit).ParameterBag;
                int df = response.Length - degree - 1;
                check(analysis["reg_df"].AsDouble == degree && analysis["res_df"].AsDouble == df,
                      $"{label}, all powers retained");
                Near(analysis["tot_sum"].AsDouble, 1704.9, "corrected total SS");
                Near(analysis["res_sum"].AsDouble, rss, "residual SS");
                Near(analysis["f"].AsDouble, (1704.9 - rss) * df / (rss * degree), "F");
                Near(analysis["p"].AsDouble, probability, "upper F probability");
                var row = ((IList<ParameterBag>)fit["*row"].AsObject).Single();
                var terms = (IList<ParameterBag>)row["*col"].AsObject;
                Near(terms[^1]["val_b"].AsDouble, leading, "leading coefficient in original units");

                fit.AddInput("gamma", .95);
                DataFrame saved = Regress.RptPolynomialRegressionConfidence(fit).ParameterBag["results"].AsDataFrame;
                double At(int column, int index) =>
                    ((DoubleVariable)saved.Variables[column]).Data[reverse ? response.Length - 1 - index : index];
                Near(At(0, 0), first, "first fitted value");
                Near(At(0, 4), fifth, "fifth fitted value");
                Near(At(0, 9), last, "last fitted value");
                Near(At(1, 4), fifthSE, "standard error of fifth fit");
                Near(At(2, 4), critical * fifthSE, "saved confidence half-width");
                Near(At(3, 4), critical * Math.Sqrt(fifthSE * fifthSE + rss / df), "saved prediction half-width");

                // Interpolate between observations. Evaluating the reported raw powers
                // here can lose the entire answer even when the fitted rows are right.
                fit.AddInput("newx", origin + 5.5 / units);
                ParameterBag prediction = Regress.RptPolynomialRegressionInterpolation(fit).ParameterBag;
                var labels = (IList<ParameterBag>)prediction["*table"].AsObject;
                check(labels[1]["lab"].AsString == "x" && labels[2]["lab"].AsString == "x^2"
                      && prediction["y_lab"].AsString == "y", $"{label}, original predictor and response labels");
                double meanWidth = critical * midpointSE;
                double newWidth = critical * Math.Sqrt(midpointSE * midpointSE + rss / df);
                Near(prediction["y_res"].AsDouble, midpoint, "interpolated value");
                Near(prediction["from_conf"].AsDouble, midpoint - meanWidth, "lower confidence limit");
                Near(prediction["to_conf"].AsDouble, midpoint + meanWidth, "upper confidence limit");
                Near(prediction["from_pred"].AsDouble, midpoint - newWidth, "lower prediction limit");
                Near(prediction["to_pred"].AsDouble, midpoint + newWidth, "upper prediction limit");
            }
        }

        Verify(5, 1999, 1, 1124056.0 / 2145, .29394308047408857, .06807692307692308,
               -10.234965034965034, 8.776689976689976, 29.696503496503496, 7.243246476141069,
               13.94140625, 6.96510003001546, 2.7764451051977934);
        Verify(2, 1e6, 1, 609187.0 / 660, .11675546888031484, -.20075757575757575,
               -5.172727272727273, 10.987878787878788, 22.154545454545456, 5.437674606779466,
               12.55625, 5.493930372219362, 2.364624251592784);
        Verify(3, 45000, 24, 899.0934731863431, .24858935041270896, 1216.4475524381753,
               -7.390209790663439, 11.621445221578139, 24.372027971817936, 6.009777875969731,
               12.556249999921908, 5.856735657156316, 2.4469118511449688);
    }
}

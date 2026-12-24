using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.R;
using StatsDirect.Templates;

internal static partial class Program
{
    // The recipes were written from the help's examples, and in two of them a degree of freedom of the example had been typed as a
    // number: 2 for the difference between the slopes of its three groups, and 1 for the deviation from linearity over its three doses.
    // A run with another number of groups or doses then had another mean square, F and P in its script than in its report.  The script of
    // a run of any size must give the table of the report.
    private static void CheckOtherSizes()
    {
        RRecipes.Folder = Metadata("Recipes");
        string folder = Path.Combine(TemporaryRoot, "statsdirect-rscript-checks", "other-sizes");
        void Compare(string size, string op, Dictionary<string, object> answers, params (string line, string keys)[] rows)
        {
            var (run, output) = Run(op, answers);
            string printed = RunR(RScriptWriter.Write(Record(run), null, null).Text, Path.Combine(folder, op + "-" + size.Replace(' ', '-')));
            List<string> differences = new();
            foreach ((string line, string keys) in rows)
            {
                string figures = printed.Split('\n').FirstOrDefault(l => l.StartsWith(line + " ", StringComparison.Ordinal));
                string[] names = keys.Split(' ');
                double[] ours = figures?.Substring(line.Length).Replace("P =", "").Replace("P < 0.0001", "0").Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(f => f == "*" ? Constant.MISSING : double.Parse(f, inv)).ToArray();
                double[] report = names.Select(name => Convert.ToDouble(output.ParameterBag[name].AsObject, inv)).ToArray();
                // six places, and four for a P value
                if (ours?.Length != names.Length || names.Where((name, i) => Math.Abs(ours[i] - report[i]) > (name.EndsWith("_p", StringComparison.Ordinal) || name == "p" ? 1.01e-4 : 1.01e-6) * Math.Max(1, Math.Abs(report[i]))).Any())
                    differences.Add($"{line}: script {(ours == null ? "none" : string.Join(" ", ours.Select(v => v.ToString(inv))))}; report {string.Join(" ", report.Select(v => v.ToString("0.######", inv)))}");
            }
            foreach (string difference in differences) Console.WriteLine($"      {op}, {size}: {difference}");
            Check(differences.Count == 0, $"the script of {op} with {size} gives the report's table");
        }

        (string, string)[] covariance =
        {
            ("Common slope", "com_ssq com_df com_msq com_vr com_p"), ("Between slopes", "bet_ssq bet_df bet_msq bet_vr bet_p"),
            ("Separate residuals", "res_ssq res_df res_msq"), ("Within groups", "grp_ssq grp_df"),
            ("Uncorrected: Between groups", "uc_bet_yy uc_bet_xy uc_bet_xx uc_bet_df"), ("Uncorrected: Within", "uc_with_yy uc_with_xy uc_with_xx uc_with_df"),
            ("Uncorrected: Total", "uc_tot_yy uc_tot_xy uc_tot_xx uc_tot_df"), ("Corrected: Between groups", "cr_bet_ssq cr_bet_df cr_bet_msq cr_bet_vr"),
            ("Corrected: Within", "cr_with_ssq cr_with_df cr_with_msq"), ("Corrected: Total", "cr_tot_ssq cr_tot_df"),
        };
        double[][] single(params double[] y) => y.Select(value => new[] { value }).ToArray();
        void Covariances(string size, double meanX, string[] titles, double[][] x, double[][][] y) =>
            Compare(size, "GroupedCovariance", new() { ["gcd"] = Covariance(titles, x, y, 0.95), ["mx0-prompted"] = meanX }, covariance);
        Covariances("two groups", 3.75, new[] { "A", "B" }, new[] { new double[] { 1, 2, 4, 6 }, new double[] { 1, 3, 5, 8 } },
            new[] { single(2, 3, 7, 12), single(1, 4, 5, 9) });
        Covariances("two groups and replicates", 2.5, new[] { "A", "B" }, new[] { new double[] { 1, 2, 4 }, new double[] { 1, 3, 4 } },
            new[] { new[] { new double[] { 2, 2.5 }, new double[] { 3, 3.5, 4 }, new double[] { 7, 8 } }, new[] { new double[] { 1, 0.5 }, new double[] { 4 }, new double[] { 5, 5.5, 4.5 } } });
        Covariances("four groups", 3.5, new[] { "A", "B", "C", "D" },
            new[] { new double[] { 1, 2, 3, 4, 5 }, new double[] { 1, 2, 3, 5, 6 }, new double[] { 2, 3, 4, 5 }, new double[] { 1, 3, 4, 6, 7 } },
            new[] { single(2.1, 3.9, 6.2, 7.8, 10.1), single(1, 2.2, 2.9, 5.2, 5.8), single(3, 4.6, 5.9, 7.7), single(0.8, 3.6, 5.1, 8.4, 9.2) });

        (string, string)[] linearity =
        {
            ("Due to regression", "reg_ssq reg_df reg_msq reg_vr reg_p"), ("Deviation of x means", "dev_ssq dev_df dev_msq dev_vr dev_p"),
            ("Within x residual", "res_ssq res_df res_msq"), ("Total", "tot_ssq tot_df"),
        };
        double[][] replicates =
        {
            new double[] { 2.1, 2.5, 1.9 }, new double[] { 3.4, 3 }, new double[] { 4.9, 5.2, 4.4, 5 }, new double[] { 5.1, 5.5, 5.9 }, new double[] { 7.2, 6.8 }, new double[] { 7.1, 7.9, 7.4 },
        };
        foreach (int doses in new[] { 2, 4, 6 })
        {
            DataFrame predictor = new(), outcomes = new();
            predictor.Variables.Add(Column("dose", Enumerable.Range(1, doses).Select(dose => (double)dose).ToArray()));
            for (int j = 0; j < doses; j++) outcomes.Variables.Add(Column("Y" + (j + 1), replicates[j]));
            Compare(doses + " doses", "GroupedLinearity", new() { ["predictor"] = predictor, ["outcomes"] = outcomes }, linearity);
        }
    }
}

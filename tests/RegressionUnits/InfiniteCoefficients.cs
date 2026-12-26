// Coefficients that may be infinite in logistic, conditional logistic, Poisson and Cox regression: the report must name them, and no others.
//
// Which they are is worked out here exactly, in whole numbers.  The likelihood rises for ever in a direction d of the coefficients if no record x stands
// against it: x.d >= 0 where everybody had the outcome, x.d <= 0 where nobody had it, and x.d = 0 where some had it and some had not (Albert and
// Anderson 1984).  The records with x.d other than 0 for some such d are fitted exactly in the limit, and say nothing on the coefficients.  A
// coefficient has a finite estimate if the other records determine it (Geyer 2009), and it is then the estimate from those records alone.
//
// With values as far apart as 1 and 450 an estimate can be finite on paper and yet out of reach: the likelihood is level, to rounding error, all the way
// from about 20 to several hundreds.  The standard error is then in the thousands.  Such a coefficient may be named or not.
using System.Globalization;
using System.Numerics;
using System.Reflection;
using System.Text.RegularExpressions;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Templates;

internal static class InfiniteCoefficients
{
    private const double Missing = double.MinValue;

    /// <summary>What a record asks of a direction of the coefficients: Row.d at least 0, or exactly 0.</summary>
    private sealed record Demand(int[] Row, bool Exactly);

    /// <summary>
    /// For each demand whether its record is one that stays: Row.d is 0 for every direction that meets all the demands.
    /// </summary>
    /// <remarks>
    /// The rows have full rank.  The directions then make a cone with its tip at 0, and each of its edges lies at right angles to as many of the rows as fix
    /// a line, one fewer than there are columns: the edges are found by trying them all.
    /// </remarks>
    private static bool[] Stay(IReadOnlyList<Demand> demands, out long[] inside)
    {
        int p = demands[0].Row.Length;
        List<int[]> rows = demands.Select(d => d.Row).GroupBy(r => string.Join(",", r)).Select(g => g.First()).ToList();
        long Along(int[] row, long[] d)
        {
            long sum = 0;
            for (int k = 0; k < p; k++)
                sum += row[k] * d[k];
            return sum;
        }
        List<long[]> edges = Choices(rows, p - 1, 0).Select(AtRightAngles).Where(d => d.Any(v => v != 0)).SelectMany(d => new[] { d, d.Select(v => -v).ToArray() })
            .Where(d => demands.All(demand => demand.Exactly ? Along(demand.Row, d) == 0 : Along(demand.Row, d) >= 0)).ToList();
        inside = Enumerable.Range(0, p).Select(k => edges.Sum(e => e[k])).ToArray();
        return demands.Select(demand => edges.All(e => Along(demand.Row, e) == 0)).ToArray();
    }

    /// <summary>Every choice of so many of the rows, from one of them on.</summary>
    private static IEnumerable<int[][]> Choices(List<int[]> rows, int count, int from)
    {
        if (count == 0)
            yield return Array.Empty<int[]>();
        else
            for (int i = from; i < rows.Count; i++)
                foreach (int[][] rest in Choices(rows, count - 1, i + 1))
                    yield return rest.Prepend(rows[i]).ToArray();
    }

    /// <summary>The direction at right angles to rows that are one fewer than their columns: each element is a determinant of the others' columns.</summary>
    private static long[] AtRightAngles(int[][] rows) =>
        Enumerable.Range(0, rows.Length + 1).Select(k => (k % 2 == 0 ? 1 : -1) * Determinant(rows.Select(r => r.Where((_, c) => c != k).Select(v => (long)v).ToArray()).ToArray())).ToArray();

    private static long Determinant(long[][] m) => m.Length == 1 ? m[0][0]
        : Enumerable.Range(0, m.Length).Sum(k => m[0][k] == 0 ? 0 : (k % 2 == 0 ? 1 : -1) * m[0][k] * Determinant(m.Skip(1).Select(r => r.Where((_, c) => c != k).ToArray()).ToArray()));

    private static int Rank(IEnumerable<int[]> rows, int p)
    {
        List<BigInteger[]> m = rows.Select(r => r.Select(v => new BigInteger(v)).ToArray()).ToList();
        int rank = 0;
        for (int c = 0; c < p && rank < m.Count; c++)
        {
            int pivot = m.FindIndex(rank, r => !r[c].IsZero);
            if (pivot < 0)
                continue;
            (m[rank], m[pivot]) = (m[pivot], m[rank]);
            for (int r = rank + 1; r < m.Count; r++)
            {
                BigInteger f = m[r][c];
                m[r] = m[r].Select((v, k) => v * m[rank][c] - f * m[rank][k]).ToArray();
            }
            rank++;
        }
        return rank;
    }

    /// <summary>The coefficients, from 0, that the rows do not determine.</summary>
    private static HashSet<int> Undetermined(List<int[]> rows, int p)
    {
        int rank = Rank(rows, p);
        return Enumerable.Range(0, p).Where(j => Rank(rows.Append(Enumerable.Range(0, p).Select(k => k == j ? 1 : 0).ToArray()), p) > rank).ToHashSet();
    }

    private static DataFrame Frame(string name, IEnumerable<double> data) => new(new DoubleVariable(data.ToArray(), name));

    private static DataFrame Predictors(IEnumerable<int[]> rows)
    {
        DataFrame frame = Frame("X1", rows.Select(r => (double)r[0]));
        for (int k = 1; k < rows.First().Length; k++)
            frame.Variables.Add(new DoubleVariable(rows.Select(r => (double)r[k]).ToArray(), "X" + (k + 1)));
        return frame;
    }

    private static List<string> Warnings(ParameterBag report)
    {
        List<string> warnings = report.ContainsKey("*warn") ? report["*warn"].AsParameterBagList.Select(w => w["warn"].AsString).ToList() : new();
        if (report.ContainsKey("warn") && report["warn"].AsString is { Length: > 0 } one)
            warnings.Add(one);
        return warnings;
    }

    /// <summary>The coefficients that the warnings name: 0 for the intercept, and k for the predictor Xk.</summary>
    private static HashSet<int> Named(IEnumerable<string> warnings)
    {
        string warning = warnings.SingleOrDefault(w => w.Contains("may be infinite")) ?? string.Empty;
        string which = Regex.Match(warning, "^(.*?) may be infinite").Groups[1].Value;
        HashSet<int> named = Regex.Matches(which, @"X(\d)").Select(m => int.Parse(m.Groups[1].Value)).ToHashSet();
        if (which.Contains("the intercept"))
            named.Add(0);
        return named;
    }

    private static T Of<T>(object context, string name) => (T)context.GetType().GetProperty(name)!.GetValue(context)!;

    /// <summary>
    /// The fit of a logistic (total not null) or Poisson regression to some records, by Newton's method.  A coefficient that they do not determine is 0.
    /// The standard error of an estimate that is out of reach is infinity: the others are then what they would be in the limit.
    /// </summary>
    private static (double[] b, double[] se) Fit(List<int[]> x, List<double> y, List<double> total, List<double> weight, List<double> offset, int p)
    {
        List<int> columns = new();
        for (int j = 0; j < p; j++)
            if (Rank(x.Select(r => columns.Append(j).Select(k => r[k]).ToArray()), columns.Count + 1) == columns.Count + 1)
                columns.Add(j);
        int q = columns.Count;
        double[] b = new double[q];
        // each column as a part of its greatest value, for the sake of rounding error
        double[] scale = columns.Select(c => (double)x.Max(r => Math.Abs(r[c]))).ToArray();
        double[][] z = x.Select(r => columns.Select((c, k) => r[c] / scale[k]).ToArray()).ToArray();
        double Eta(int i, double[] at) => offset[i] + z[i].Select((v, k) => at[k] * v).Sum();
        double LogLikelihood(double[] at) => Enumerable.Range(0, x.Count).Sum(i => weight[i] * (total != null
            ? y[i] * Eta(i, at) - total[i] * (Eta(i, at) > 0 ? Eta(i, at) + Math.Log(1 + Math.Exp(-Eta(i, at))) : Math.Log(1 + Math.Exp(Eta(i, at))))
            : y[i] * Eta(i, at) - Math.Exp(Eta(i, at))));
        double[,] inverse = new double[q, q];
        bool[] outOfReach = new bool[q];
        for (int pass = 0; pass < 500; pass++)
        {
            double[] score = new double[q];
            double[,] information = new double[q, 2 * q];
            for (int i = 0; i < x.Count; i++)
            {
                double mu = total != null ? total[i] / (1 + Math.Exp(-Eta(i, b))) : Math.Exp(Eta(i, b)), v = total != null ? mu * (1 - mu / total[i]) : mu;
                for (int j = 0; j < q; j++)
                {
                    score[j] += weight[i] * (y[i] - mu) * z[i][j];
                    for (int k = 0; k < q; k++)
                        information[j, k] += weight[i] * v * z[i][j] * z[i][k];
                }
            }
            double[] whole = Enumerable.Range(0, q).Select(j => information[j, j]).ToArray();
            for (int j = 0; j < q; j++)
            {
                information[j, q + j] = 1;
                information[j, j] += 1e-13 * whole[j] + 1e-300; // too little to change an estimate, and enough for a step where nothing is left to go by
            }
            bool nearlyLost = false;
            for (int j = 0; j < q; j++)
            {
                double pivot = information[j, j];
                nearlyLost |= pivot < 1e-9 * whole[j];
                for (int k = 0; k < 2 * q; k++)
                    information[j, k] /= pivot;
                for (int r = 0; r < q; r++)
                {
                    double f = information[r, j];
                    if (r != j)
                        for (int k = 0; k < 2 * q; k++)
                            information[r, k] -= f * information[j, k];
                }
            }
            double[] step = new double[q];
            for (int j = 0; j < q; j++)
                for (int k = 0; k < q; k++)
                {
                    inverse[j, k] = information[j, q + k];
                    step[j] += inverse[j, k] * score[k];
                }
            // No step moves a linear predictor that still tells something by more than 3: a longer one can end where nothing is left to go by
            double furthest = Enumerable.Range(0, x.Count).Where(i => Math.Abs(Eta(i, b)) < 30).Select(i => Math.Abs(z[i].Select((v, k) => step[k] * v).Sum())).Append(0).Max();
            double size = Math.Min(1, 3 / furthest), before = LogLikelihood(b);
            while (size > 1e-6 && !(LogLikelihood(b.Select((v, j) => v + size * step[j]).ToArray()) >= before - 1e-12 * Math.Abs(before)))
                size /= 2;
            b = b.Select((v, j) => v + size * step[j]).ToArray();
            if (size == 1 && step.All(v => Math.Abs(v) < 1e-11))
                break;
            // The likelihood has stopped rising, and what is left to know an estimate by is about to be lost to rounding error
            if (nearlyLost && LogLikelihood(b) - before < 1e-9 * (1 + Math.Abs(before)))
            {
                outOfReach = Enumerable.Range(0, q).Select(j => inverse[j, j] > 1e4).ToArray();
                break;
            }
        }
        double[] all = new double[p], se = new double[p];
        for (int j = 0; j < q; j++)
            (all[columns[j]], se[columns[j]]) = (b[j] / scale[j], outOfReach[j] ? double.PositiveInfinity : Math.Sqrt(inverse[j, j]) / scale[j]);
        return (all, se);
    }

    /// <summary>How many of the sets of data that went wrong are shown.</summary>
    internal static int Shown = 4;

    private sealed class Tally(string what, Action<bool, string> check)
    {
        private int finite, some, all, wrong;
        private double worst;
        public int Sets { get; private set; }
        private readonly List<string> problems = new();

        /// <summary>A standard error, beside predictors with values of 1 and more, that says that the estimate is out of reach.</summary>
        public const double Beyond = 1000;

        public void Add(HashSet<int> undetermined, HashSet<int> named, int coefficients, double difference, Func<string> data, HashSet<int>? outOfReach = null)
        {
            Sets++;
            named = named.Where(j => undetermined.Contains(j) || outOfReach == null || !outOfReach.Contains(j)).ToHashSet();
            if (undetermined.Count == 0) finite++;
            else if (undetermined.Count == coefficients) all++;
            else some++;
            worst = Math.Max(worst, difference);
            if (undetermined.SetEquals(named) && difference < 1e-4)
                return;
            wrong++;
            if (problems.Count < Shown)
                problems.Add($"infinite {{{string.Join(",", undetermined.Order())}}}, named {{{string.Join(",", named.Order())}}}, others off by {difference:G3} standard errors: {data()}");
        }

        /// <summary>
        /// A fit of matched sets or a Cox regression.  The estimates that are finite, beside some that are not, are compared with those of a fit of what is
        /// left in the limit.
        /// </summary>
        public void Add(HashSet<int> undetermined, (double[] b, double[] se, List<string> warnings) fit, int coefficients, Func<string> data, Func<(double[] b, double[] se, List<string> warnings)> inTheLimit)
        {
            double difference = 0;
            HashSet<int> outOfReach = new();
            if (undetermined.Count < coefficients)
            {
                var limit = undetermined.Count == 0 ? fit : inTheLimit();
                for (int j = 0; j < coefficients; j++)
                    if (!undetermined.Contains(j) && limit.se[j] > Beyond)
                        outOfReach.Add(j + 1);
                    else if (!undetermined.Contains(j))
                        difference = Math.Max(difference, Math.Max(Math.Abs(fit.b[j] - limit.b[j]), Math.Abs(fit.se[j] - limit.se[j])) / limit.se[j]);
            }
            Add(undetermined.Select(j => j + 1).ToHashSet(), Named(fit.warnings), coefficients, double.IsNaN(difference) ? 1e9 : difference,
                () => data() + " | " + string.Join(" ", fit.b.Select(v => v.ToString("G4"))) + " | " + string.Join(" ", fit.warnings.Select(w => w.Length > 90 ? w[..90] : w)), outOfReach);
        }

        public void Refused(string message, Func<string> data)
        {
            Sets++;
            wrong++;
            if (problems.Count < Shown)
                problems.Add($"\"{message}\": {data()}");
        }

        public void Report()
        {
            check(wrong == 0, $"{what}: the warning names the coefficients without a finite estimate, and no others, in {Sets - wrong} of {Sets} sets of data "
                + $"({finite} with none, {some} with some, {all} with every coefficient); the others are right within {worst:G2} of a standard error");
            foreach (string problem in problems)
                Console.WriteLine("     " + (problem.Length > 900 ? problem[..900] : problem));
            check(finite >= Sets / 10 && some >= Sets / 20 && all >= Sets / 100, $"{what}: the sets of data are of all three kinds");
        }
    }

    // A predictor of a few whole values, at times far apart
    private static Func<int> Predictor(System.Random random)
    {
        int kind = random.Next(5);
        int far = random.Next(6) == 0 ? 50 : 1;
        return () => kind switch
        {
            0 or 1 => random.Next(2),
            2 => random.Next(4),
            3 => random.Next(5) - 2,
            _ => random.Next(12) == 0 ? 9 * far : random.Next(3)
        };
    }

    /// <summary>Two or three predictors, and a coefficient for each of them.</summary>
    private static (Func<int[]> values, double[] slopes) Model(System.Random random, double steepest)
    {
        Func<int>[] predictors = Enumerable.Range(0, 2 + random.Next(2)).Select(_ => Predictor(random)).ToArray();
        return (() => predictors.Select(f => f()).ToArray(), predictors.Select(_ => (2 * random.NextDouble() - 1) * steepest).ToArray());
    }

    private static double Along(double[] slopes, int[] x) => slopes.Zip(x, (b, v) => b * v).Sum();

    internal static void Glm(bool poisson, int wanted, int first, IFormatting host, Action<bool, string> check, params int[] also)
    {
        Tally tally = new(poisson ? "Poisson regression" : "logistic regression", check);
        foreach (int set in also.Concat(Enumerable.Range(first, int.MaxValue - first)))
        {
            if (tally.Sets == wanted + also.Length)
                break;
            System.Random random = new(set);
            int n = 8 + random.Next(23);
            bool intercept = random.Next(8) != 0, grouped = !poisson && random.Next(3) == 0, weighted = random.Next(4) == 0, exposed = poisson && random.Next(2) == 0;
            (Func<int[]> values, double[] slopes) = Model(random, 3);
            List<int[]> predictors = Enumerable.Range(0, n).Select(_ => values()).ToList();
            List<int[]> x = predictors.Select(r => intercept ? r.Prepend(1).ToArray() : r).ToList();
            int p = x[0].Length;
            double a = random.NextDouble() * 3 - (poisson ? 2.5 : 1.5);
            List<double> y = new(), total = new(), exposure = new(), weight = new();
            for (int i = 0; i < n; i++)
            {
                double eta = Math.Clamp(a + Along(slopes, predictors[i]), -30, 30);
                exposure.Add(exposed ? 1 + random.Next(20) : 1);
                weight.Add(weighted ? 1 + random.Next(3) / 2.0 : 1);
                total.Add(grouped ? 1 + random.Next(4) : 1);
                if (poisson)
                {
                    double left = random.NextDouble(), mean = Math.Min(20, exposure[i] * Math.Exp(Math.Min(eta, 3)) / (exposed ? 10 : 1)), term = Math.Exp(-mean);
                    int count = 0;
                    while (left > term && count < 60)
                    {
                        left -= term;
                        count++;
                        term *= mean / count;
                    }
                    y.Add(count);
                }
                else
                    y.Add(Enumerable.Range(0, (int)total[i]).Count(_ => random.NextDouble() < 1 / (1 + Math.Exp(-eta))));
            }
            if (Rank(x, p) < p || y.All(v => v == 0) || !poisson && y.SequenceEqual(total))
                continue;
            // the records with the same predictors stand together: with an event and without one, they ask for 0
            List<Demand> demands = Enumerable.Range(0, n).Select(i =>
            {
                List<int> same = Enumerable.Range(0, n).Where(k => x[k].SequenceEqual(x[i])).ToList();
                bool nobody = same.All(k => y[k] == 0), everybody = !poisson && same.All(k => y[k] == total[k]);
                return new Demand(nobody ? x[i].Select(v => -v).ToArray() : x[i], !nobody && !everybody);
            }).ToList();
            bool[] stay = Stay(demands, out _);
            HashSet<int> undetermined = Undetermined(Enumerable.Range(0, n).Where(i => stay[i]).Select(i => x[i]).ToList(), p);
            string Data() => $"set {set}, {(intercept ? "" : "no intercept, ")}" + string.Join(" ", Enumerable.Range(0, n).OrderBy(i => predictors[i][0]).ThenBy(i => predictors[i][1])
                .Select(i => $"({string.Join(",", predictors[i])}){y[i]}" + (poisson ? exposed ? "/" + exposure[i] : "" : "/" + total[i]) + (weighted ? "w" + weight[i].ToString(CultureInfo.InvariantCulture) : "")));
            ParameterBag input = new();
            input.AddInput("gamma", .95);
            input.AddInput("intercept", intercept);
            input.AddInput("grouping", grouped ? "grouped" : "individual");
            if (grouped)
                input.AddInput("total", Frame("Total", total));
            input.AddInput("response", Frame("Y", y));
            input.AddInput("has-exposure", exposed ? "true" : "false");
            if (exposed)
                input.AddInput("exposure", Frame("Exposure", exposure));
            input.AddInput("weights", weighted);
            if (weighted)
                input.AddInput("weight", Frame("Weight", weight));
            input.AddInput("predictors", Predictors(predictors));
            try
            {
                ParameterBag report = (poisson ? Regress.RptPoissonRegression(host, input) : Regress.RptLogisticRegression(host, input)).ParameterBag;
                object context = report["context"].AsObject;
                double[] b = Of<double[]>(context, "B"), se = Of<double[]>(context, "Se");
                List<int> left = Enumerable.Range(0, n).Where(i => stay[i]).ToList();
                double difference = 0;
                HashSet<int> outOfReach = new();
                if (undetermined.Count < p)
                {
                    var limit = Fit(left.Select(i => x[i]).ToList(), left.Select(i => y[i]).ToList(), poisson ? null : left.Select(i => total[i]).ToList(),
                        left.Select(i => weight[i]).ToList(), left.Select(i => Math.Log(exposure[i])).ToList(), p);
                    for (int j = 0; j < p; j++)
                        if (!undetermined.Contains(j) && limit.se[j] > Tally.Beyond)
                            outOfReach.Add(intercept ? j : j + 1);
                        else if (!undetermined.Contains(j))
                            difference = Math.Max(difference, Math.Max(Math.Abs(b[j + 1] - limit.b[j]), Math.Abs(se[j + 1] - limit.se[j])) / limit.se[j]);
                }
                HashSet<int> named = Named(Warnings(report)), names = undetermined.Select(j => intercept ? j : j + 1).ToHashSet();
                tally.Add(names, named, p, double.IsNaN(difference) ? 1e9 : difference, () => Data() + " | " + string.Join(" ", b.Skip(1).Take(p).Select(v => v.ToString("G4"))) + " | " + string.Join(" ", Warnings(report).Select(w => w.Length > 90 ? w[..90] : w)), outOfReach);
            }
            catch (Exception ex)
            {
                tally.Refused(ex.GetType().Name + " " + ex.Message, Data);
            }
        }
        tally.Report();
    }

    /// <summary>A conditional logistic regression: the coefficients, their standard errors and the warnings.</summary>
    private static (double[] b, double[] se, List<string> warnings) Conditional(IReadOnlyList<(int set, bool isCase, int[] x)> records)
    {
        int[] sets = records.Select(r => r.set).Distinct().ToArray();
        ClassifierVariable strata = new() { Title = "Set" };
        strata.EnsureLength(records.Count);
        for (int i = 0; i < records.Count; i++)
            strata.SetData(i, Array.IndexOf(sets, records[i].set));
        for (int g = 0; g < sets.Length; g++)
            strata.Groups.Add(new StatsDirect.Data.Group("set " + g, g) { NBin = records.Count(r => r.set == sets[g]) });
        ParameterBag input = new();
        input.AddInput("gamma", .95);
        input.AddInput("stratum", new DataFrame(strata));
        input.AddInput("case-control", Frame("Case", records.Select(r => r.isCase ? 1.0 : 0.0)));
        input.AddInput("predictors", Predictors(records.Select(r => r.x)));
        input.AddInput("show-counts", false);
        ParameterBag report = RegressRpt.RptConditionalLogisticRegression(input).ParameterBag;
        IList<ParameterBag> estimates = report["*est"].AsParameterBagList;
        return (estimates.Select(e => e["b"].AsDouble).ToArray(), estimates.Select(e => e["se"].AsDouble).ToArray(), Warnings(report));
    }

    /// <summary>
    /// Matched sets.  What counts is each case beside each control of its set: the likelihood rises for ever in the direction d if (case - control).d is at
    /// least 0 for all of them.  In the limit a set is left with the cases and controls that are level at its boundary, and the others count for nothing.
    /// </summary>
    internal static void Matched(int wanted, int first, Action<bool, string> check, params int[] also)
    {
        Tally tally = new("conditional logistic regression", check);
        foreach (int set in also.Concat(Enumerable.Range(first, int.MaxValue - first)))
        {
            if (tally.Sets == wanted + also.Length)
                break;
            System.Random random = new(set);
            (Func<int[]> values, double[] slopes) = Model(random, 2.5);
            int p = slopes.Length;
            List<(int set, bool isCase, int[] x)> records = new();
            int sets = 5 + random.Next(12);
            for (int s = 0; s < sets; s++)
            {
                int cases = random.Next(5) == 0 ? 2 : 1;
                List<int[]> members = Enumerable.Range(0, cases + 1 + random.Next(3)).Select(_ => values()).ToList();
                for (int c = 0; c < cases; c++)
                {
                    double[] odds = members.Select(m => Math.Exp(Math.Clamp(Along(slopes, m), -30, 30))).ToArray();
                    double left = random.NextDouble() * odds.Sum();
                    int chosen = 0;
                    while (chosen < odds.Length - 1 && (left -= odds[chosen]) > 0)
                        chosen++;
                    records.Add((s, true, members[chosen]));
                    members.RemoveAt(chosen);
                }
                records.AddRange(members.Select(m => (s, false, m)));
            }
            List<Demand> demands = records.Where(r => r.isCase).SelectMany(c => records.Where(k => !k.isCase && k.set == c.set)
                .Select(k => new Demand(c.x.Zip(k.x, (a, b) => a - b).ToArray(), false))).Where(d => d.Row.Any(v => v != 0)).ToList();
            if (Rank(demands.Select(d => d.Row), p) < p)
                continue;
            bool[] stay = Stay(demands, out long[] inside);
            HashSet<int> undetermined = Undetermined(demands.Where((_, i) => stay[i]).Select(d => d.Row).ToList(), p);
            string Data() => $"set {set}: " + string.Join(" ", records.GroupBy(r => r.set).Select(g => string.Join("", g.Select(r => (r.isCase ? "*" : "") + $"({string.Join(",", r.x)})"))));
            try
            {
                var fit = Conditional(records);
                long Level(int[] x) => x.Zip(inside, (v, d) => v * d).Sum();
                tally.Add(undetermined, fit, p, Data, () => Conditional(records.GroupBy(r => r.set).SelectMany(g =>
                {
                    long level = g.Where(r => r.isCase).Min(r => Level(r.x));
                    return level > g.Where(r => !r.isCase).Max(r => Level(r.x)) ? Enumerable.Empty<(int, bool, int[])>() : g.Where(r => Level(r.x) == level);
                }).ToList()));
            }
            catch (Exception ex)
            {
                tally.Refused(ex.GetType().Name + " " + ex.Message, Data);
            }
        }
        tally.Report();
    }

    /// <summary>A Cox regression: the coefficients, their standard errors and the warnings.</summary>
    private static (double[] b, double[] se, List<string> warnings) Hazards(IReadOnlyList<(int[] x, double time, bool died, int stratum)> subjects)
    {
        ParameterBag input = new();
        input.AddInput("times", Frame("Time", subjects.Select(s => s.time)));
        input.AddInput("events", Frame("Event", subjects.Select(s => s.died ? 1.0 : 0.0)));
        input.AddInput("predictors", Predictors(subjects.Select(s => s.x)));
        if (subjects.Any(s => s.stratum > 0))
            input.AddInput("strata", new DataFrame(new ClassifierVariable { Title = "Stratum", Data = subjects.Select(s => (double)s.stratum).ToArray() }));
        input.AddInput("centre-continuous-covariates", false);
        ParameterBag report = Coxreg.RptCoxRegression(input).ParameterBag;
        double[,,] fit = (double[,,])report["ARR3"].AsObject;
        int[] coefficients = Enumerable.Range(1, subjects[0].x.Length).ToArray();
        return (coefficients.Select(j => fit[1, j, 1]).ToArray(), coefficients.Select(j => fit[1, j, 2]).ToArray(), Warnings(report));
    }

    /// <summary>
    /// Cox regression.  What counts is each event beside each other subject at risk at its time, in the same stratum: the likelihood rises for ever in the
    /// direction d if (event - other).d is at least 0 for all of them.  In the limit an event is left with those at risk who are level with it.
    /// </summary>
    internal static void Cox(int wanted, int first, Action<bool, string> check, params int[] also)
    {
        Tally tally = new("Cox regression", check);
        foreach (int set in also.Concat(Enumerable.Range(first, int.MaxValue - first)))
        {
            if (tally.Sets == wanted + also.Length)
                break;
            System.Random random = new(set);
            (Func<int[]> values, double[] slopes) = Model(random, 3);
            int p = slopes.Length;
            int n = 8 + random.Next(23), strata = 1 + random.Next(4) / 3, times = random.Next(2) == 0 ? 6 : 1000;
            List<(int[] x, double time, bool died, int stratum)> subjects = Enumerable.Range(0, n).Select(i =>
            {
                int[] x = values();
                double hazard = Math.Exp(Math.Clamp(Along(slopes, x), -20, 20));
                double time = Math.Ceiling(times * (1 - Math.Exp(-Math.Pow(-Math.Log(1 - random.NextDouble()) / hazard, 0.3))));
                return (x, time, random.NextDouble() < 0.75, i % strata);
            }).ToList();
            var risks = subjects.Select((s, i) => (s, others: subjects.Where((o, k) => k != i && o.stratum == s.stratum && o.time >= s.time).Select(o => o.x).ToList()))
                .Where(e => e.s.died).ToList();
            List<Demand> demands = risks.SelectMany(e => e.others.Select(o => new Demand(e.s.x.Zip(o, (a, b) => a - b).ToArray(), false))).Where(d => d.Row.Any(v => v != 0)).ToList();
            if (demands.Count == 0 || Rank(demands.Select(d => d.Row), p) < p)
                continue;
            bool[] stay = Stay(demands, out long[] inside);
            HashSet<int> undetermined = Undetermined(demands.Where((_, i) => stay[i]).Select(d => d.Row).ToList(), p);
            string Data() => $"set {set}: " + string.Join(" ", subjects.OrderBy(s => s.stratum).ThenBy(s => s.time)
                .Select(s => $"{s.time}{(s.died ? "" : "+")}({string.Join(",", s.x)})" + (strata > 1 ? "s" + s.stratum : "")));
            try
            {
                var fit = Hazards(subjects);
                long Level(int[] x) => x.Zip(inside, (v, d) => v * d).Sum();
                // in the limit an event is a stratum of its own, with those who are left beside it
                tally.Add(undetermined, fit, p, Data, () => Hazards(risks.SelectMany((e, i) => e.others.Where(o => Level(o) == Level(e.s.x)).Select(o => (o, 2.0, false, i)).Prepend((e.s.x, 1.0, true, i))).ToList()));
            }
            catch (Exception ex)
            {
                tally.Refused(ex.GetType().Name + " " + ex.Message, Data);
            }
        }
        tally.Report();
    }

    private static ParameterBag Report(bool poisson, IFormatting host, double[] x, double[] y)
    {
        ParameterBag input = new();
        input.AddInput("gamma", .95);
        input.AddInput("intercept", true);
        input.AddInput("grouping", "individual");
        input.AddInput("response", Frame("Y", y));
        input.AddInput("has-exposure", "false");
        input.AddInput("weights", false);
        input.AddInput("predictors", Frame("X", x));
        return (poisson ? Regress.RptPoissonRegression(host, input) : Regress.RptLogisticRegression(host, input)).ParameterBag;
    }

    /// <summary>
    /// Observations whose fitted probability or count is 0 or 1 to rounding error, though every coefficient has a finite estimate.  They stay in the fit and
    /// in its tests, as in R, and a note says how many they are.  Up to 5.4.28 logistic regression left them out, which gave its likelihood ratio test 4
    /// degrees of freedom here instead of 1, and Poisson regression stopped with a deviance of 0.  The figures are those of glm in R 4.6.2.
    /// </summary>
    private static void AtTheEdge(IFormatting host, Action<bool, string> check)
    {
        double[] x = { 1.1, 2.3, 3.2, 3.9, 4.4, 5.1, 5.8, 6.3, 7.2, 8.1, 9.4, 10.2 }, died = { 0, 0, 1, 0, 0, 1, 0, 1, 1, 0, 1, 1 }, count = { 9, 7, 6, 4, 5, 3, 2, 3, 1, 1, 0, 1 };
        void Same(string what, ParameterBag report, double[] expected, string degrees, string note)
        {
            double[] b = Of<double[]>(report["context"].AsObject, "B");
            double[] got = { b[1], b[2], report["dev"].AsDouble, report["x2"].AsDouble };
            string warnings = string.Join(" | ", Warnings(report));
            check(got.Zip(expected, (g, e) => Math.Abs(g / e - 1)).Max() < 1e-6 && degrees == Degrees(report) && warnings == note,
                $"{what}: the figures of R ({string.Join(" ", got.Select(v => v.ToString("G8", CultureInfo.InvariantCulture)))}, degrees of freedom {Degrees(report)}; \"{warnings}\")");
        }
        string Degrees(ParameterBag report) => report.ContainsKey("df_lr") ? $"{report["df"].AsDouble} and {report["df_lr"].AsDouble}" : $"{report["df_dev"].AsDouble} and {report["df_x2"].AsDouble}";
        Same("logistic regression with three observations far out", Report(false, host, x.Concat(new[] { 90.5, 95, 120 }).ToArray(), died.Concat(new[] { 1.0, 1, 1 }).ToArray()),
            new[] { -2.485628, 0.4479633, 13.456152, 6.734198 }, "13 and 1", "3 of the 15 observations have a fitted probability of 0 or 1, to rounding error.");
        Same("Poisson regression with one observation far out", Report(true, host, x.Append(200).ToArray(), count.Append(0).ToArray()),
            new[] { 2.647168, -0.3052523, 3.1512114, 29.774855 }, "11 and 1", "1 of the 13 observations has a fitted count of 0, to rounding error.");
    }

    /// <summary>
    /// Many observations: up to 5.4.28 logistic and Poisson regression set aside a table of the number of observations squared, 7 GB for these 30,000.
    /// </summary>
    private static void ManyObservations(IFormatting host, Action<bool, string> check)
    {
        const int n = 30000;
        System.Random random = new(7);
        double[] x = Enumerable.Range(0, n).Select(i => 4.0 * i / n - 2).ToArray(); // no two alike: logistic regression puts equal rows together
        foreach (bool poisson in new[] { false, true })
        {
            double[] y = x.Select(v => poisson ? Enumerable.Range(0, 8).Count(_ => random.NextDouble() < Math.Exp(0.5 * v) / 8) : random.NextDouble() < 1 / (1 + Math.Exp(-0.5 * v)) ? 1.0 : 0).ToArray();
            long before = GC.GetTotalAllocatedBytes(true);
            double slope = Of<double[]>(Report(poisson, host, x, y)["context"].AsObject, "B")[2];
            long used = (GC.GetTotalAllocatedBytes(true) - before) >> 20;
            check(Math.Abs(slope - 0.5) < 0.1 && used < 400, $"{(poisson ? "Poisson" : "logistic")} regression of {n} observations: slope {slope:G4}, {used} MB of memory in all");
        }
    }

    public static void Check(IFormatting host, Action<bool, string> check)
    {
        // The sets that follow the first number of each kind are rare ones, found among 300,000, that an earlier form of the fit or of the warning got wrong
        Glm(false, 600, 542901, host, check, 1002137, 2006164, 3005522, 3006054, 4001744, 4004108, 4006719, 4007279, 100011175, 100017621);
        Glm(true, 600, 542902, host, check, 22006149);
        Matched(400, 542903, check, 1001646, 2000085, 3002935, 4001213, 4003583, 7001158, 11004002);
        Cox(600, 542904, check, 1000557, 2000524, 2004832, 3003361, 3004037);
        AtTheEdge(host, check);
        ManyObservations(host, check);
    }
}

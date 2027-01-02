using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Xml.Serialization;
using StatsDirect.Data;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.Utilities;

internal static class Program
{
    /// <summary>The single numbers that are asked for in the unit of the readings.</summary>
    public static readonly HashSet<string> Readings = ["popmean", "popsd", "population-mean", "newx", "newy", "xa"];

    /// <summary>The columns that hold numbers of people, codes or weights, though the program does not check it: they are whole numbers in
    /// every run. So is what goes into a function whose value is not in proportion to it, such as a logarithm, or into a table of growth.</summary>
    private static readonly HashSet<string> counts =
    [
        "*.weight", "*.weights", "AbridgedLifetable.*", "ChildGrowth.*", "ChiSquareGoodnessOfFit.*", "Detabulate.*", "Diversity.*", "Effect.*", "ExactChiRbyC.*", "ExactChiRbyCScreen.*", "ExactFisherRbyC.*",
        "ExpandFrequencies.*", "ChiWoolfWorksheet.*", "FollowUpLifetable.*", "LadderPowers.*", "LogisticRegression.response", "LogisticRegression.total", "MetaCorrelation.*", "MetaIncidenceRateDifference.*",
        "MetaIncidenceRateRatio.*", "MetaSummary.*", "Mantel.*", "PetoMeta.*", "Logit.subjects", "Logit.responders", "Probit.subjects", "Probit.responders", "PoissonConfidenceInterval.*", "PoissonRegression.exposure", "PoissonRegression.response", "Preferences.*", "ProportionMeta.*", "RateDirect.*", "RateSmr.*", "RelativeRiskMeta.*", "RiskDifference.*", "Stdrr.*",
        "TransformAngular.*", "TransformLog.*", "TransformLog10.*", "TransformLogit.*", "TransformProbit.*"
    ];

    /// <summary>The columns that say of each person whether the event happened: 0 or 1.</summary>
    private static readonly HashSet<string> events = ["CoxRegression.events", "KaplanMeier.deaths", "LogRank.deaths", "SurvivalPlot.cdatNew", "WeiLachin.censor"];

    /// <summary>The kinds of column to try for a question, in this order: the first that the program's own checks let pass is given.</summary>
    public static string[] Kinds(string operation, string question) =>
        events.Contains(operation + "." + question) ? ["yes or no"]
        : operation == "UniversalAgreement" && question != "data" ? ["design"]
        // Only survival times change units. The event indicator, proportions and
        // confidence limits must describe the same series at every scale.
        : operation == "SurvivalPlot" && question is "ydatNew" or "ydatlNew" or "ydatuNew" ? ["fractions"]
        : operation + "." + question is "AbridgedLifetable.fractions" or "MetaCorrelation.r" ? ["fractions"]
        : counts.Contains(operation + "." + question) || counts.Contains(operation + ".*") || counts.Contains("*." + question) ? ["counts", "yes or no", "order"]
        : ["readings", "counts", "yes or no", "order"];

    /// <summary>The operations that this test does not run, and why.</summary>
    private static readonly Dictionary<string, string> leftOut = new()
    {
        ["AnalysisOptions"] = "it opens a window", ["GraphicsOptions"] = "it opens a window",
        ["ExportWorksheet"] = "it opens a window", ["ImportWorksheet"] = "it opens a window",
        ["SearchAndReplace"] = "it opens a window", ["SearchAndReplaceAdvanced"] = "it changes an open worksheet",
        ["GroupExtract"] = "its rules are typed in a panel of its own", ["TextCode"] = "its codes are typed in a panel of its own",
        ["LOESS"] = "it runs R", ["MethodComparisonRegression"] = "it runs R"
    };

    /// <summary>The figures that do not have to agree, and why.  The operation, the output with its indices left empty, and the runs: tenths and
    /// hundredths, or the one with a blank row.</summary>
    private static readonly (string Operation, string Output, string Runs, string Why)[] expected =
    [
        ("", @"candidatePredictors\[\]\[\]|[dD]ichotomousCovariates", "decimals", "the values that are offered: 0.5 for a predictor with the values 0 and 1, the mean for others"),
        ("", @"(^|/)\*?chart\.rows$", "decimals", "a chart for each predictor that is not 0 or 1"),
        ("", @"(^|/)msg$", "decimals", "a remark if the values that are offered have been left as they were"),
        ("AbridgedLifetable", @"^(elb_mc|med)_[lu]ci$", "", "limits from a simulation"),
        ("LogisticRegression", "^LogisticRegressionBootstrap/", "", "limits from a simulation"),
        ("ConvertUnits", "", "decimals", "Fahrenheit is no multiple of Celsius"),
        ("Probit|Logit", @"(^|/)(a|x)$", "decimals", "the constant of a line whose x is the logarithm of the dose, and a dose given as its logarithm"),
        ("PoissonRegression", @"^PoissonRegressionIRR/(\*pop|cov|statsdirect)", "decimals", "only a predictor with the values 0 and 1 has two populations"),
        ("LinearizedEstimates.*", "", "decimals", "the constants of curves in powers and exponentials have units of their own"),
        ("PCR.*", @"^PCR(Scores|Coefficients)/.*\.res$", "decimals", "the sign of a component is arbitrary, and so is the direction of one without variance"),
        ("Frequency", "", "blank", "the table has a row for blank cells"),
        ("UnivariateSummary.*", @"^(\*fields\[\]\.\*results\[\]\.result|output\[\]\[\]|sheet1\[\]\[\])$", "blank", "the number of missing values"),
        ("Combine|Detabulate|Rotate|GroupCategorise", "", "blank", "a worksheet with the rows as they are, or their numbers"),
        ("GroupSplit", "", "blank", "a column for the rows without a group"),
        ("Preferences", "", "blank", "a person without a preference")
    ];

    private static bool Expected(string operation, string output, bool blank) => expected.Any(e =>
        (e.Operation == "" || Regex.IsMatch(operation, "^(" + e.Operation + ")$")) && (e.Runs == "" || e.Runs == (blank ? "blank" : "decimals")) && (e.Output == "" || Regex.IsMatch(output, e.Output)));

    private static bool blanked, notAllowed;

    // the operations that have given a result, by themselves or after another
    private static readonly SortedSet<string> finished = [];
    // whether an operation has given a figure with a choice from one of its lists
    private static readonly Dictionary<string, bool> choices = [];

    // what stopped an operation without a message of its own: each kind of it, where, how often and with which data first
    private static readonly SortedDictionary<string, (int Count, string First)> crashes = [];

    // the questions of all operations: their columns come back among the results
    private static readonly HashSet<string> asked = [];

    private static readonly CultureInfo inv = CultureInfo.InvariantCulture;
    private static readonly Dictionary<string, Operation> loaded = [];

    internal static Operation Load(string name)
    {
        if (loaded.TryGetValue(name, out Operation operation)) return operation;
        using TextReader reader = File.OpenText(Path.Combine(Folder, name + ".xml"));
        operation = (Operation)new XmlSerializer(typeof(Operation)).Deserialize(reader);
        operation.FixAfterLoading();
        return loaded[name] = operation;
    }

    // a figure that there is none of is the missing value, or what is not a number
    private static string Text(object o) => o switch
    {
        null => "null",
        double d => d == double.MinValue || double.IsNaN(d) ? "missing" : d.ToString("R", inv),
        IFormattable f => f.ToString(null, inv),
        _ => o.ToString()
    };

    // everything that an operation gives, by the name of the output, the rows of its lists and the cells of its columns included
    private static void Collect(string prefix, ParameterBag bag, Dictionary<string, string> given)
    {
        foreach (string k in bag.Keys)
        {
            object o;
            try { o = bag[k]?.AsObject; } catch { continue; }
            if (o is StatsDirect.Charting.ChartDefinition) continue;
            if (o is DataFrame frame) Collect(prefix + k, frame, given);
            else if (o is System.Collections.IEnumerable rows && o is not string)
            {
                int i = 0;
                foreach (object row in rows)
                {
                    i++;
                    if (row is ParameterBag r) Collect($"{prefix}{k}[{i}].", r, given);
                    else if (row is double or int or string) given[$"{prefix}{k}[{i}]"] = Text(row);
                }
                given[$"{prefix}{k}.rows"] = i.ToString(inv);
            }
            else if (o is null or IFormattable or string or bool) given[prefix + k] = Text(o);
        }
    }

    private static void Collect(string prefix, DataFrame frame, Dictionary<string, string> given)
    {
        int j = 0;
        foreach (IVariable variable in frame.Variables)
        {
            j++;
            if (variable == null) continue;
            for (int i = 0; i < variable.Length; i++) given[$"{prefix}[{j}][{i + 1}]"] = Text(variable.DataAsObject(i));
        }
        given[$"{prefix}.columns"] = j.ToString(inv);
    }

    internal static readonly string Folder = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == "Operations").Value;

    /// <summary>Whether an operation is offered after another one, whose results it needs.</summary>
    private static bool Follows(string name) => followers.Value.Contains(name);
    private static readonly Lazy<HashSet<string>> followers = new(() => [.. Directory.GetFiles(Folder, "*.xml").Select(Path.GetFileNameWithoutExtension)
        .SelectMany(n => (Load(n).SuggestedOperations ?? []).Where(next => next.Name != n).Select(next => next.Name))]);

    // one run of an operation, and of each operation that can follow it, with the readings moved by the places given
    private static Dictionary<string, string> Run(string name, int seed, int places, bool blank, List<string> said, bool workedOut = false)
    {
        Dictionary<string, string> given = [];
        Host first = null;
        StepOutput output = Step(name, seed, places, blank, workedOut, null, "", given, said, ref first);
        if (output == null) return given;
        int n = 0;
        foreach (SuggestedOperation next in Load(name).SuggestedOperations ?? [])
        {
            Host following = first;
            Step(next.Name, seed + 7919 * ++n, places, blank, workedOut, output.ParameterBag, next.Name + "/", given, said, ref following);
        }
        return given;
    }

    private static StepOutput Step(string name, int seed, int places, bool blank, bool workedOut, ParameterBag before, string prefix, Dictionary<string, string> given, List<string> said, ref Host answering)
    {
        Host host = new(seed, places, blank, workedOut, answering);
        answering = host;
        try
        {
            ParameterBag context = new();
            if (before != null) foreach (string key in before.Keys) context[key] = before[key];
            Operation operation = Load(name);
            host.Operation = operation;
            ITemplateProcessor processor = new TemplateProcessor(host);
            StepOutput output = processor.Execute(operation, context);
            finished.Add(name);
            if (output?.ParameterBag != null) Collect(prefix, output.ParameterBag, given);
            int f = 0;
            foreach (DataFrame frame in host.Frames) Collect($"{prefix}sheet{++f}", frame, given);
            bool figures = given.Any(g => g.Key.StartsWith(prefix, StringComparison.Ordinal) && double.TryParse(g.Value, NumberStyles.Float, inv, out _));
            foreach (string choice in host.Choices) choices[choice] = choices.GetValueOrDefault(choice) || figures;
            return output;
        }
        catch (Exception ex)
        {
            Exception inner = ex;
            while (inner.InnerException != null) inner = inner.InnerException;
            if (inner is NotAllowed || host.Refused)
            {
                notAllowed = true;
                return null;
            }
            if (inner is IndexOutOfRangeException or NullReferenceException or InvalidCastException or OverflowException or DivideByZeroException or ArgumentOutOfRangeException or KeyNotFoundException)
            {
                string at = Regex.Match(inner.StackTrace ?? "", @"at StatsDirect\.(?:Builtins|Numerics|Charting|UI|Templates|TemplateProcessing)\.([\w.+]+)[^\r\n]*?(?::line (\d+))?\r?\n").Value.Trim();
                string what = $"{inner.GetType().Name} {Regex.Replace(at, @" in .*\\", " in ")}";
                crashes[what] = crashes.TryGetValue(what, out var earlier) ? (earlier.Count + 1, earlier.First) : (1, $"{name}{(blank ? " with a blank row" : "")}, places {places}: {string.Join("; ", host.Said)}");
            }
            // what the program could not make sense of it reports as an error of its own; an operation that only follows another one says so too when it is run alone
            else if (inner.Message.StartsWith("Internal error", StringComparison.Ordinal) && (before != null || !Follows(name)))
            {
                string what = $"{name}: {Regex.Replace(inner.Message.Split('\n')[0], "[0-9][0-9.]*", "#")}";
                crashes[what] = crashes.TryGetValue(what, out var earlier) ? (earlier.Count + 1, earlier.First) : (1, $"places {places}: {string.Join("; ", host.Said)}");
            }
            foreach (string choice in host.Choices) choices.TryAdd(choice, false);
            given[prefix + "refused"] = (inner is Refusal or TemplateOperationCancelledException ? "" : inner.GetType().Name + ": ") + Regex.Replace(inner.Message.Split('\n')[0], "[0-9][0-9.]*", "#");
            return null;
        }
        finally { blanked |= host.Blanked; asked.UnionWith(host.Asked); said.Add((prefix == "" ? "" : prefix + " ") + string.Join("; ", host.Said)); }
    }

    // the same figure, or one that is a power of ten of the other because it is in the unit of the readings
    private static bool Same(string a, string b)
    {
        if (a == b) return true;
        if (a != "missing" && b == "missing" && double.TryParse(a, NumberStyles.Float, inv, out double ratio) && ratio > 0 && Math.Abs(Math.Log(ratio)) * 100 > 700) return true;   // e to this power is beyond the largest number
        if (!double.TryParse(a, NumberStyles.Float, inv, out double x) || !double.TryParse(b, NumberStyles.Float, inv, out double y))
            return Regex.Replace(a, @"[-+0-9.E]+", "#") == Regex.Replace(b, @"[-+0-9.E]+", "#");
        if (Math.Abs(x) <= 1e-9 && Math.Abs(y) <= 1e-9) return true;
        if (double.IsInfinity(x) || double.IsInfinity(y) || x == 0 || y == 0) return false;
        // for an odds ratio or a ratio of hazards for a difference of one unit it is the logarithm that is in proportion to the unit
        return PowerOfTen(y / x) || x > 0 && y > 0 && PowerOfTen(Math.Log(y) / Math.Log(x));
    }

    private static bool PowerOfTen(double ratio)
    {
        if (!(ratio > 0) || double.IsInfinity(ratio)) return false;
        double power = Math.Round(Math.Log10(ratio));
        return Math.Abs(power) <= 40 && Math.Abs(ratio / Math.Pow(10, power) - 1) <= 1e-7;
    }

    // whether an output can be compared: not if one of the two runs of its operation was refused, but the refusal itself
    private static bool Comparable(string key, Dictionary<string, string> a, Dictionary<string, string> b)
    {
        string prefix = key.Contains('/') ? key[..(key.IndexOf('/') + 1)] : "";
        return (a.ContainsKey("refused") == b.ContainsKey("refused") || key == "refused")
            && (a.ContainsKey(prefix + "refused") == b.ContainsKey(prefix + "refused") || key == prefix + "refused");
    }

    // the figures of each kind, such as those of one column of a list, in their order and without the missing ones
    private static Dictionary<string, (string Key, List<string> Figures)> Filled(Dictionary<string, string> given)
    {
        Dictionary<string, (string Key, List<string> Figures)> kinds = [];
        foreach (var (key, figure) in given)
        {
            string kind = Regex.Replace(key, @"\[\d+\](?=[^\[]*$)", "[]");
            if (!kinds.TryGetValue(kind, out var list)) kinds[kind] = list = (key, []);
            string rest = Regex.Replace(figure, @"\s*\(Warning: \d+ out of \d+ rows were skipped[^)]*\)|(\r?\n|Note: |Warning: )?\d+ (observations?|rows?|records?|pairs?|subjects?)[^.]*(dropped|left out|not used|ignored)[^.]*\.?( *Make sure [^.]*\.?)?", "").TrimEnd();
            if (rest is not ("missing" or "null" or "" or "*")) list.Figures.Add(rest);
        }
        return kinds;
    }

    // the same figure but for the rounding of sums that are added up in the same order
    private static bool Near(string a, string b) => a == b || double.TryParse(a, NumberStyles.Float, inv, out double x) && double.TryParse(b, NumberStyles.Float, inv, out double y)
        && (Math.Abs(x) <= 1e-9 && Math.Abs(y) <= 1e-9 || Math.Abs(x - y) <= 1e-9 * Math.Max(Math.Abs(x), Math.Abs(y)));

    private static int Seed(string name, int set)
    {
        uint hash = 2166136261;
        foreach (char c in name) hash = (hash ^ c) * 16777619;
        return (int)((hash + 104729u * (uint)set) & 0x3fffffff);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        int sets = args.Length > 0 ? int.Parse(args[0], inv) : 12, part = args.Length > 2 ? int.Parse(args[1], inv) : 0, of = args.Length > 2 ? int.Parse(args[2], inv) : 1;
        string only = Environment.GetEnvironmentVariable("DECIMAL_READINGS_ONLY");
        _ = typeof(TemplateProcessor).Assembly.GetType("StatsDirect.UI.SdApplication").GetProperty("SoleInstance", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);   // the application registers the built-in functions
        int index = 0, compared = 0, failed = 0;
        // DECIMAL_READINGS_ONLY="direct" runs these checks alone
        int direct = part == 0 && only is null or "direct" ? Direct.Run() : 0;
        foreach (string name in Directory.GetFiles(Folder, "*.xml").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal))
        {
            if (index++ % of != part || only != null && !only.Split(' ').Contains(name)) continue;
            string definition = File.ReadAllText(Path.Combine(Folder, name + ".xml"));
            if (leftOut.TryGetValue(name, out string reason)) { Console.WriteLine($"left out {name}: {reason}"); continue; }
            var time = System.Diagnostics.Stopwatch.StartNew();
            Dictionary<string, (int Count, string First)> other = [];
            Dictionary<string, int> refusals = [];
            int ran = 0, done = 0;
            for (int set = 0; set < sets && time.Elapsed.TotalSeconds < 20; set++)
            {
                List<string> said = [];
                Dictionary<string, string> whole = Run(name, Seed(name, set), 0, false, said);
                ran++;
                if (whole.TryGetValue("refused", out string why)) refusals[why] = refusals.GetValueOrDefault(why) + 1; else done++;
                if (ran == 12 && done == 0) break;
                List<Dictionary<string, string>> all = [whole];
                // the report says that the estimates may be infinite: where the search for them stopped is no figure to compare
                bool infinite = whole.Any(g => g.Key.Contains("warn", StringComparison.Ordinal) && g.Value.Contains("may be infinite", StringComparison.Ordinal));
                void Differs(string key, string x, string y, string how)
                {
                    string prefix = key.Contains('/') ? key[..(key.IndexOf('/') + 1)] : "", output = Regex.Replace(key, @"\[\d+\]", "[]"), kind = how + output;
                    if (Expected(name, output, how == "blank ")) return;
                    var had = other.GetValueOrDefault(kind);
                    other[kind] = (had.Count + 1, had.First ?? $"{(x.Length > 110 ? x[..110] : x)} against {(y.Length > 110 ? y[..110] : y)} in set {set}: {string.Join(" ", said.Where((_, i) => i == 0 || said[i].StartsWith(prefix, StringComparison.Ordinal) && prefix != ""))}");
                }
                for (int places = 1; places <= 2; places++)
                {
                    Dictionary<string, string> decimals = Run(name, Seed(name, set), places, false, []);
                    all.Add(decimals);
                    compared++;
                    foreach (string key in whole.Keys.Union(decimals.Keys).ToList())
                        if ((!infinite || key.EndsWith("refused", StringComparison.Ordinal)) && Comparable(key, whole, decimals) && !Same(whole.GetValueOrDefault(key, "(none)"), decimals.GetValueOrDefault(key, "(none)")))
                            Differs(key, whole.GetValueOrDefault(key, "(none)"), decimals.GetValueOrDefault(key, "(none)"), places == 1 ? "tenths " : "hundredths ");
                    if (places != 1) continue;
                    // the same tenths, each worked out as the difference of a reading after and one before: every method has to take them for the same readings
                    Dictionary<string, string> differences = Run(name, Seed(name, set), 1, false, [], true);
                    all.Add(differences);
                    compared++;
                    foreach (string key in decimals.Keys.Union(differences.Keys).Where(key => decimals.GetValueOrDefault(key, "(none)") != differences.GetValueOrDefault(key, "(none)")).ToList())
                        Differs(key, decimals.GetValueOrDefault(key, "(none)"), differences.GetValueOrDefault(key, "(none)"), "worked out ");
                }
                // the same whole numbers as thirtieths, each worked out as the difference of the means of three readings after and three before
                Dictionary<string, string> thirtieths = Run(name, Seed(name, set), Host.Thirtieths, false, []), changes = Run(name, Seed(name, set), Host.Thirtieths, false, [], true);
                all.Add(thirtieths);
                all.Add(changes);
                compared++;
                foreach (string key in thirtieths.Keys.Union(changes.Keys).ToList())
                    if ((!infinite || key.EndsWith("refused", StringComparison.Ordinal)) && Comparable(key, thirtieths, changes) && !Same(thirtieths.GetValueOrDefault(key, "(none)"), changes.GetValueOrDefault(key, "(none)")))
                        Differs(key, thirtieths.GetValueOrDefault(key, "(none)"), changes.GetValueOrDefault(key, "(none)"), "changes in means ");
                // the same whole numbers with a row in which every cell is blank: the figures are those without the row
                blanked = notAllowed = false;
                Dictionary<string, string> gapped = Run(name, Seed(name, set), 0, true, []);
                all.Add(gapped);
                if (blanked && !notAllowed && !infinite)
                {
                    compared++;
                    var with = Filled(gapped);
                    foreach (var (kind, (key, figures)) in Filled(whole).Union(with.Where(e => !whole.ContainsKey(e.Value.Key))).DistinctBy(e => e.Key))
                    {
                        string[] there = with.TryGetValue(kind, out var found) ? [.. found.Figures] : [];
                        if (!Comparable(key, whole, gapped) || kind.EndsWith(".rows", StringComparison.Ordinal) || asked.Contains(key[(key.IndexOf('/') + 1)..].Split('[')[0]) || Regex.IsMatch(kind, "(LeftOut|leftOut|omitted|\\bmsg|[mM]issing|coxRecords|coxRecordOf\\[\\]|polynomialRowsOfRecords\\[\\]|\\*(yfit|studentised|jackknife|predictorValues|events|residuals|pearson)\\[\\]\\.(index|idx))$") || figures.Count == there.Length && figures.Zip(there).All(e => Near(e.First, e.Second))) continue;
                        Differs(key, string.Join(" ", figures.Take(8)), string.Join(" ", there.Take(8)), "blank ");
                    }
                }
                if (Environment.GetEnvironmentVariable("DECIMAL_READINGS_SHOW") == set.ToString(inv))
                {
                    Console.WriteLine(string.Join(Environment.NewLine, said));
                    foreach (string key in all.SelectMany(g => g.Keys).Distinct()) Console.WriteLine($"  {key}: {string.Join(" | ", all.Select(g => g.GetValueOrDefault(key, "(none)")))}");
                }
            }
            string most = refusals.Count == 0 ? "" : ", refused " + refusals.Values.Sum() + " (" + refusals.MaxBy(e => e.Value).Key + ")";
            Console.WriteLine($"{(other.Count == 0 ? "same" : "OTHER")} {name}: {ran} sets{(most.Length > 150 ? most[..150] : most)}, {time.ElapsedMilliseconds} ms{(other.Count == 0 ? "" : $", {other.Count} figures")}");
            if (other.Count == 0) continue;
            failed++;
            foreach (var (kind, (count, first)) in other.OrderByDescending(e => e.Value.Count).Take(14)) Console.WriteLine($"    {kind}: {count} times; {(first.Length > 420 ? first[..420] : first)}");
        }
        Console.WriteLine("FINISHED " + string.Join(" ", finished));
        foreach (var (what, (count, first)) in crashes) Console.WriteLine($"CRASH {what}: {count} times; first {(first.Length > 420 ? first[..420] : first)}");
        // an operation that never gave a result has not been tested
        List<string> never = only != null || of > 1 ? [] : [.. Directory.GetFiles(Folder, "*.xml").Select(Path.GetFileNameWithoutExtension).Where(n => !finished.Contains(n) && !leftOut.ContainsKey(n)).Order(StringComparer.Ordinal)];
        if (never.Count > 0) Console.WriteLine("NEVER A RESULT: " + string.Join(" ", never));
        // nor has a choice from a list with which there was never a figure (few sets do not reach every choice; the funnel plot after a logistic regression
        // has its figures in the chart: tests/RScript, funnel-plot)
        List<string> without = sets < 100 ? [] : [.. choices.Where(c => !c.Value && !c.Key.StartsWith("LogisticRegressionFunnelPlot ", StringComparison.Ordinal)).Select(c => c.Key).Order(StringComparer.Ordinal)];
        foreach (string choice in without) Console.WriteLine("NEVER A FIGURE WITH " + choice);
        Console.WriteLine($"{compared} comparisons, {finished.Count} operations gave results, {failed} with other figures, {crashes.Count} kinds of stop without a message of the program");
        return direct + failed + crashes.Count + never.Count + without.Count == 0 ? 0 : 1;
    }
}

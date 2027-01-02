using System.Globalization;
using System.Reflection;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.TemplateProcessing;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

/// <summary>
/// Answers the questions of an operation by itself, in the same way each time for one seed: a column of numbers has small whole
/// numbers, or the same numbers with their decimal point moved by the places given.
/// </summary>
internal sealed class Host : ITemplateHost, IProgressBar
{
    private readonly System.Random draw;
    private readonly int places;
    private readonly int rows;
    private readonly int start;
    private readonly int greatest;
    private readonly Dictionary<string, int> lengths = [];
    private readonly List<int[]> earlier = [];
    private readonly Dictionary<string, int[]> people = [];
    private static readonly Dictionary<string, string> parts = new() { ["sr"] = "sn", ["xr"] = "xn", ["responders"] = "subjects", ["response"] = "total", ["deaths"] = "population" };
    private readonly bool blank;
    private readonly System.Random before;
    private readonly int gap;
    private readonly HashSet<int> withGap = [];
    private int used;

    /// <summary>What was answered, for a message.</summary>
    public List<string> Said { get; } = [];
    /// <summary>What was chosen from the lists of options: operation, question and value</summary>
    public readonly List<string> Choices = [];

    /// <summary>The names of the questions for columns.</summary>
    public HashSet<string> Asked { get; } = [];

    /// <summary>Whether the program does not let a selection with a blank cell pass.</summary>
    public bool Refused { get; private set; }

    /// <summary>Whether a blank cell was put into the columns.</summary>
    public bool Blanked { get; private set; }

    /// <param name="before">The one that answered the operation before, if this one follows it: more columns have to be as long as its.</param>
    /// <param name="places">How far the decimal point is moved, or <see cref="Thirtieths"/> for whole numbers over 30: changes in the mean of three readings
    /// with one decimal, which are no decimals themselves.</param>
    /// <param name="workedOut">Whether the readings are differences that a worksheet worked out, 5.3 - 4.1 for 1.2, in place of typed ones.</param>
    public Host(int seed, int places, bool blank, bool workedOut, Host before = null)
    {
        if (workedOut) this.before = new System.Random(seed + 2);
        draw = new System.Random(seed);
        this.places = places;
        this.blank = blank;
        gap = before?.gap ?? new System.Random(seed + 1).Next(3);
        start = draw.Next(6);
        rows = draw.Next(4) == 0 ? 8 + draw.Next(9) : 2 + draw.Next(6);
        if (before != null) rows = before.used > 0 ? before.used : before.rows;
        greatest = new[] { 2, 3, 5, 12, 40 }[draw.Next(5)];
    }

    public const int Thirtieths = -30;

    /// <summary>The whole number with its decimal point moved: read from its text, as a cell is, so that 3 is 0.3 and not 3 * 0.1.</summary>
    private double Reading(int whole) => places == Thirtieths ? whole / 30.0 : double.Parse(whole.ToString(CultureInfo.InvariantCulture) + "E-" + places.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    /// <summary>The reading as it was typed, or as the difference of a reading after and one before.</summary>
    private double Cell(int whole)
    {
        if (before == null) return Reading(whole);
        if (places == Thirtieths)
        {
            // three readings of 90 to 180 before, and after them three whose sum is that many tenths more
            int[] first = { before.Next(900, 1800), before.Next(900, 1800), before.Next(900, 1800) };
            int one = before.Next(-9, 10), two = before.Next(-9, 10);
            static double Mean(int a, int b, int c) => (a / 10.0 + b / 10.0 + c / 10.0) / 3.0;
            return Mean(first[0] + one, first[1] + two, first[2] + whole - one - two) - Mean(first[0], first[1], first[2]);
        }
        int earlier = before.Next(100, 1000);
        return Reading(whole + earlier) - Reading(earlier);
    }

    /// <summary>A column of whole numbers. Some do not vary, some lie on a line, some are an earlier column with a number added or in
    /// another order: these are the ones whose differences, means and residuals are the same or 0.</summary>
    private int[] Column(int length)
    {
        int[] before = earlier.Count == 0 ? null : earlier[draw.Next(earlier.Count)];
        int kind = draw.Next(12), add = draw.Next(1 + greatest), step = 1 + draw.Next(3), first = 1 + draw.Next(greatest);
        int[] values = new int[length];
        for (int i = 0; i < length; i++)
            values[i] = kind switch
            {
                0 => first,
                1 => first + step * i,
                2 or 3 when before != null => before[i % before.Length] + add,
                4 or 5 when before != null => before[(length - 1 - i) % before.Length],
                6 when before != null => 2 * before[i % before.Length] + add,
                _ => 1 + draw.Next(greatest)
            };
        earlier.Add(values);
        return values;
    }

    public ParameterBag FillParameter(ITemplateProcessor processor, Parameter parameter, ParameterBag context, bool shouldCombine)
    {
        if (parameter.HasAcquireIfTrue && !parameter.AcquireIfTrue(processor, context))
            return new ParameterBag();
        switch (parameter)
        {
            case FrameParameter frame: return Frame(processor, frame, context);
            case Frame2DParameter frame2D: return Frame2D(processor, frame2D, context);
            case OptionsParameter options:
            {
                ParameterBag ticks = new();
                foreach (OptionsOption option in options.Options)
                    ticks.AddInput(option.Name, draw.Next(3) == 0 ? !option.Selected : option.Selected);
                return ticks;
            }
            case OptionParameter option:
            {
                ParameterBag Chose(ParameterBag answer)
                {
                    if (answer.ContainsKey(option.Name) && answer[option.Name] != null) Choices.Add($"{Operation.Name} {option.Name}={answer[option.Name].AsObject}");
                    return answer;
                }
                ParameterBag chosen = option.AllDefaults(processor, context);
                bool open = option.DefaultValue(processor, context) == null;   // nothing is chosen yet: the user has to
                if (option.Options.Count > 0 && (open || draw.Next(2) == 0 && chosen.ContainsKey(option.Name) && chosen[option.Name] != null))
                {
                    // (the coefficients of a polynomial of a degree above 5 keep fewer figures than are compared here)
                    object value = option.Options[draw.Next(option.Name == "degree" ? Math.Min(4, option.Options.Count) : option.Options.Count)].Value;
                    if (!open && chosen[option.Name].AsObject is int && int.TryParse((string)value, out int whole)) value = whole;
                    return Chose(new ParameterBag(option.Name, FilledParameterFactory.Input(value)));
                }
                return Chose(chosen);
            }
            case StringParameter text:
                return new ParameterBag(text.Name, FilledParameterFactory.Input(text.Name == "expression" ? "X1*2" : text.DefaultValue(processor, context) ?? "text"));
            case BooleanParameter yes:
                return new ParameterBag(yes.Name, FilledParameterFactory.Input(draw.Next(3) == 0 ? !(yes.DefaultValue(processor, context) ?? false) : yes.DefaultValue(processor, context) ?? false));
            case ConfidenceIntervalParameter level:
                return new ParameterBag(level.Name, FilledParameterFactory.Input(0.95));
            case IntegerParameter number:
                return new ParameterBag(number.Name, FilledParameterFactory.Input(number.Name.Contains("seed", StringComparison.OrdinalIgnoreCase) ? 4711
                    : number.Name.Contains("iterations", StringComparison.OrdinalIgnoreCase) ? Math.Max(number.MinimumValue, 200)
                    : Operation.Name == "PropPairs" && number.Name == "n" ? 20 + draw.Next(10)
                    : number.DefaultValue(processor, context) ?? Math.Min(number.MaximumValue, Math.Max(number.MinimumValue, 1) + draw.Next(3))));
            case DoubleParameter amount:
            {
                double? usual = amount.DefaultValue(processor, context);
                if (Operation.Name.StartsWith("Size", StringComparison.Ordinal) && usual == null)   // probabilities, a correlation or a ratio
                    usual = amount.Name switch { "p0" => 0.1 + 0.1 * draw.Next(3), "p1" or "ps" or "r1" => 0.5 + 0.1 * draw.Next(3), "r" or "rr" => 2, _ => null };
                if (amount.Name == "target" && usual == null) usual = 0.1 * (2 + draw.Next(6));   // the proportion that the units of a funnel plot are compared with
                double least = amount.MinimumValue(processor, context), most = amount.MaximumValue(processor, context);
                if (Program.Readings.Contains(amount.Name) && (usual == null || draw.Next(2) == 0) && !(least == 0 && most == 1)) usual = Reading(1 + draw.Next(greatest));
                double value = usual ?? Math.Min(most, Math.Max(least, 1 + draw.Next(greatest)));
                Said.Add($"{amount.Name} {value.ToString("R", CultureInfo.InvariantCulture)}");
                return new ParameterBag(amount.Name, FilledParameterFactory.Input(value));
            }
            case PickVariablesParameter pick when context != null && context.ContainsKey(pick.ParameterName ?? ""):
            {
                int all = context[pick.ParameterName].AsDataFrame.VariableCount, least = Math.Max(1, pick.MinimumVariables);
                int many = Math.Min(all, Math.Max(least, Math.Min(pick.MaximumVariables, least)));
                return new ParameterBag(pick.Name, FilledParameterFactory.Input(Enumerable.Range(0, all).OrderBy(_ => draw.Next()).Take(many).ToArray()));
            }
            case GroupedCovarianceParameter groups:
                return new ParameterBag(groups.Name, FilledParameterFactory.Input(Covariance()));
            case DateParameter date:
                return new ParameterBag(date.Name, FilledParameterFactory.Input(new DateTime(2026, 1 + draw.Next(12), 1 + draw.Next(28))));
            case SpecialParameter { SpecialType: "addedConstant" } added:
                return new ParameterBag(added.Name, FilledParameterFactory.Input(0.0));
            case SpecialParameter { SpecialType: "scores" }:
            {
                ParameterBag scores = new();
                foreach (string name in new[] { "values1", "values2" }) scores.AddInput(name, Enumerable.Range(1, 12).Select(i => (double)i).ToArray());
                return scores;
            }
            case SpecialParameter { SpecialType: "1-to-n" or "chi-2-column" or "chi-3-column" or "likelihood" or "person-time-size" or "rr-index" or "raters-2d" } grid:
            {
                // a grid of numbers of people, which stay whole numbers
                int across = grid.SpecialType switch { "1-to-n" => 1, "chi-3-column" or "person-time-size" => 3, "raters-2d" => 3, _ => 2 }, down = grid.SpecialType == "raters-2d" ? 3
                    : context != null && context.TryGetValue(grid.Name, out FilledParameter offered) && offered?.AsObject is DataFrame before ? before.Variables[0].Length : 2 + draw.Next(3);
                DataFrame counts = new();
                for (int c = 0; c < across; c++)
                    counts.Variables.Add(new DoubleVariable(Enumerable.Range(1, down).Select(i => grid.SpecialType == "chi-3-column" && c == 2 ? i : (double)(1 + draw.Next(12)) * (grid.SpecialType == "person-time-size" && c > 0 ? 100 : 1)).ToArray(), "Column " + (c + 1).ToString(CultureInfo.InvariantCulture)));
                return new ParameterBag(grid.Name, FilledParameterFactory.Input(counts));
            }
            case SpecialParameter { SpecialType: "rubric" or "frame" }:
                return new ParameterBag();   // words to read, or where the results are to go
            case PickFromListParameter list when context != null && context.ContainsKey(list.Source ?? ""):
            {
                IVariable names = context[list.Source].AsDataFrame.Variables[0];
                bool[] picked = new bool[names is ClassifierVariable groups ? groups.SortedCategoryNames.Length : names.Length];
                for (int i = 0, one = draw.Next(picked.Length); i < picked.Length; i++) picked[i] = i == one || list.AllowMultiple && draw.Next(2) == 0;
                return new ParameterBag(list.Name, FilledParameterFactory.Input(picked));
            }
            case EditGridParameter grid when context != null && context.ContainsKey(grid.Source ?? ""):
            {
                DataFrame offered = context[grid.Source].AsDataFrame, typed = new();
                foreach (IVariable v in offered.Variables)
                    typed.Variables.Add(v.Title == grid.ValueVariable
                        ? new StringVariable(Enumerable.Range(0, v.Length).Select(_ => Reading(1 + draw.Next(greatest)).ToString("R", CultureInfo.InvariantCulture)).ToArray(), v.Title) : v);
                return new ParameterBag(grid.Name, FilledParameterFactory.Input(typed));
            }
            case Double2By2ByKParameter strata:
            {
                int k = 1 + draw.Next(4);
                DataFrame tables = new();
                for (int c = 1; c <= 2; c++) tables.Variables.Add(new DoubleVariable(Enumerable.Range(0, 2 * k).Select(_ => (double)(1 + draw.Next(greatest + 5))).ToArray(), "Column " + c.ToString(CultureInfo.InvariantCulture)));
                return new ParameterBag(strata.Name, FilledParameterFactory.Input(tables));
            }
            case SpecialParameter or EditGridParameter or PickFromListParameter or PickVariablesParameter:
                throw new NotSupportedException(parameter.GetType().Name + " " + parameter.Name);
            case Double2By2Parameter table:
            {
                ParameterBag cells = new();
                foreach (string name in new[] { table.TopLeftName, table.TopRightName, table.BottomLeftName, table.BottomRightName })
                    cells.AddInput(name, (double)(1 + draw.Next(greatest)));
                return cells;
            }
        }
        return parameter.AllDefaults(processor, context);
    }

    /// <summary>Two or three groups of pairs of readings, with replicates of y at each x: groups with the same slope, or on a line, among them.</summary>
    private GroupedCovarianceData Covariance()
    {
        int groups = 2 + draw.Next(2), most = 2 + draw.Next(4), replicates = 1 + draw.Next(3), slope = draw.Next(3), kind = draw.Next(4);
        GroupedCovarianceData data = new()
        {
            a = new double[groups + 1], b = new double[groups + 1], bnam = new string[groups + 1], cx = new ColumnData[groups + 1], k = groups, maxr = most, maxreps = replicates, minMax = new MinMax(),
            nxi = new int[groups + 1], ny = new int[groups + 1, most + 1], rssx = new double[groups + 1], xlab = "x", xmean = new double[groups + 1],
            xt = new double[groups + 1, most + 1], y = new double[groups + 1, most + 1, replicates + 1], ymean = new double[groups + 1]
        };
        List<string> said = [];
        for (int g = 1; g <= groups; g++)
        {
            data.nxi[g] = most;
            data.cx[g] = new ColumnData { Title = "group " + g.ToString(CultureInfo.InvariantCulture), Rows = most };
            int[] x = Enumerable.Range(1, 1 + greatest + most).OrderBy(_ => draw.Next()).Take(most).ToArray();
            int above = 1 + draw.Next(greatest);
            for (int j = 1; j <= most; j++)
            {
                data.xt[g, j] = Cell(x[j - 1]);
                data.ny[g, j] = replicates;
                for (int r = 1; r <= replicates; r++)
                {
                    data.y[g, j, r] = Cell(kind == 0 ? above + slope * x[j - 1] : kind == 1 ? above : 1 + draw.Next(greatest));
                    said.Add($"{g}:{data.xt[g, j].ToString("R", CultureInfo.InvariantCulture)},{data.y[g, j, r].ToString("R", CultureInfo.InvariantCulture)}");
                }
            }
        }
        Said.Add("pairs " + string.Join(" ", said));
        return data;
    }

    private ParameterBag Frame(ITemplateProcessor processor, FrameParameter question, ParameterBag context)
    {
        if (question.Data != null) return new ParameterBag(question.Name, FilledParameterFactory.Input(question.Data.Frame));
        int least = Math.Max(1, question.MinimumColumns(processor, context)), most = question.MaximumColumns(processor, context);
        if (most < least) most = least;
        int columns = Math.Min(most, least + (draw.Next(3) == 0 ? 0 : draw.Next(4)));
        int length = question.HasLength ? question.Length(processor, context) : rows;
        // a column that is as long as an earlier one with its blank cell has one in the same row
        bool beside = blank && question.HasLength && withGap.Contains(length);
        if (beside) length--;
        if (!question.CanSelect && context != null && context.ContainsKey(question.Name) && context[question.Name].AsObject is DataFrame offered) length = offered.Variables[0].Length;   // a grid that has its rows already
        foreach (string other in question.SameLengthAsParameter ?? [])
            if (lengths.TryGetValue(other, out int same)) length = same;
        bool alike = !question.CanSelect || question.ColumnsAreSameLength || question.PreserveRowAlignment || question.HasLength || (question.SameLengthAsParameter?.Count ?? 0) > 0 || draw.Next(3) > 0;
        bool square = question.Validators?.Any(v => v.ValidatorName == "Square") == true, bins = question.Validators?.Any(v => v.ValidatorName == "SquareBins") == true;
        if (square) length = new[] { 4, 9, 16 }[draw.Next(3)];
        if (Operation.Name == "UniversalAgreement") length = 2 * Math.Max(2, length / 2);
        bool exact = Operation.Name.StartsWith("Exact", StringComparison.Ordinal);
        if (exact)
        {
            length = Math.Min(length, 4);
            columns = Math.Max(least, Math.Min(columns, 3));
        }
        if (Operation.Name is "Probit" or "Logit") length = Math.Max(6, length);
        lengths[question.Name] = length;
        if (used == 0) used = length;
        Asked.Add(question.Name);
        bool gapped = blank && !square && !bins && question.CanSelect && (beside || !question.HasLength)
            && question.SelectionMode is DataAcquisitionMode.NumericReplaceMissing or DataAcquisitionMode.NumericPreserveRows or DataAcquisitionMode.NumericCodingTextToDummiesPreserveRows
            or DataAcquisitionMode.TextWithFormulae or DataAcquisitionMode.DateReplaceMissing or DataAcquisitionMode.Variant or DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns or DataAcquisitionMode.Text;
        T[] Gap<T>(T[] values, T missing) => gapped ? [.. values.Take(gap), missing, .. values.Skip(gap)] : values;
        if (gapped)
        {
            Blanked = true;
            withGap.Add(length + 1);
        }
        // the first kind of column that the program's own checks of the selection let pass, with decimals too
        foreach (string kind in bins ? new[] { "of a Latin square" } : question.DataAcquisitionMode is DataAcquisitionMode.CategoryReplaceMissing or DataAcquisitionMode.CategoryCombineAllColumns ? [Program.Kinds(Operation.Name, question.Name)[0] == "design" ? "design" : "groups"]
            : question.DataAcquisitionMode is DataAcquisitionMode.Text or DataAcquisitionMode.TextNoTitles or DataAcquisitionMode.TextWithFormulae ? ["labels"]
            : question.DataAcquisitionMode is DataAcquisitionMode.DateReplaceMissing ? ["dates"] : Program.Kinds(Operation.Name, question.Name))
        {
            DataFrame now = new(), test = new();
            for (int c = 0; c < columns; c++)
            {
                int n = alike || c == 0 ? length : Math.Max(2, length - draw.Next(3));
                string title = columns == 1 ? question.Name : question.Name + (c + 1).ToString(CultureInfo.InvariantCulture);
                switch (kind)
                {
                    case "groups":
                    case "design":
                    {
                        int groups = Math.Min(n, 2 + draw.Next(2));
                        // in the design of an agreement study each of two observers has seen every object once
                        double[] of = Enumerable.Range(0, n).Select(i => (double)(kind == "design" ? question.Name == "raters" ? i % 2 : question.Name == "objects" ? i / 2 : 0
                            : i < groups ? i : draw.Next(groups))).ToArray();
                        // as the program reads them: the groups in the order of their first rows, a blank cell as a group of its own whose rows have the missing value
                        string[] labels = Gap(of.Select(v => "group " + (char)('A' + (int)v)).ToArray(), Formatting.MISSINGLABEL);
                        List<string> seen = labels.Distinct().ToList();
                        now.Variables.Add(new ClassifierVariable
                        {
                            Title = title,
                            Data = labels.Select(l => l == Formatting.MISSINGLABEL ? Constant.MISSING : seen.IndexOf(l)).ToArray(),
                            Groups = seen.Select((l, i) => new Group(l, i) { NBin = labels.Count(x => x == l) }).ToList()
                        });
                        break;
                    }
                    case "dates":
                        now.Variables.Add(new DateVariable(Gap(Column(n).Select(d => new DateTime(2026, 1, 1).AddDays(d)).ToArray(), DateTime.MinValue), title));
                        break;
                    case "labels":
                        now.Variables.Add(new StringVariable(Gap(Enumerable.Range(1, n).Select(i => "row " + i.ToString(CultureInfo.InvariantCulture)).ToArray(), ""), title));
                        break;
                    default:
                    {
                        int[] whole = kind switch
                        {
                            "yes or no" => Enumerable.Range(0, n).Select(i => i < 2 ? i : draw.Next(2)).ToArray(),
                            "order" => Enumerable.Range(1, n).ToArray(),
                            "of a Latin square" => Enumerable.Range(0, n).Select(i => Latin(question.Name, i, (int)Math.Round(Math.Sqrt(n)))).ToArray(),
                            _ when Operation.Name is "Probit" or "Logit" => Enumerable.Range(0, n).Select(i => question.Name == "dose" ? start + 2 * i + 1
                                : question.Name == "subjects" ? 40 + 3 * i : (int)Math.Round((40 + 3 * i) / (1 + Math.Exp(start + 1 - 7.0 * (i + 1) / n)))).ToArray(),
                            _ => exact ? Column(n).Select(v => 1 + v % 6).ToArray() : Column(n)
                        };
                        // responders, or deaths, are some of the people of the column before
                        if (kind == "counts" && parts.TryGetValue(question.Name, out string total) && people.TryGetValue(total, out int[] all))
                            whole = whole.Select((v, i) => i < all.Length ? Math.Min(v, all[i]) : v).ToArray();
                        if (kind == "counts") people[question.Name] = whole;
                        var reading = new DoubleVariable(Gap(whole.Select(v => kind == "readings" ? Cell(v) : kind == "fractions" ? (1 + v % 9) / 10.0 : v).ToArray(), Constant.MISSING), title);
                        if (before != null && kind == "readings")
                        {
                            double[] targets = Gap(whole.Select(Reading).ToArray(), Constant.MISSING);
                            typeof(DoubleVariable).GetField("DecimalCalculations", System.Reflection.BindingFlags.Instance |
                                System.Reflection.BindingFlags.NonPublic)!.SetValue(reading,
                                Enumerable.Range(0, targets.Length).ToDictionary(i => i, i => targets[i]));
                        }
                        now.Variables.Add(reading);
                        // one that asks for whole numbers must not pass because all of these are tens
                        test.Variables.Add(new DoubleVariable(whole.Select(v => kind == "readings" ? v / 10.0 - (v != 0 && v % 10 == 0 ? 0.05 : 0) : kind == "fractions" ? (1 + v % 9) / 10.0 : v).ToArray(), title));
                        break;
                    }
                }
            }
            if (test.VariableCount > 0 && !Passes(processor, question, context, test)) continue;
            Said.Add($"{question.Name} ({kind}) " + string.Join(" | ", now.Variables.Select(v => string.Join(",", Enumerable.Range(0, v.Length).Select(i => v is DoubleVariable d ? d.Data[i].ToString("R", CultureInfo.InvariantCulture) : v.DataAsObject(i))))));
            if (gapped && !Passes(processor, question, context, now))
            {
                Refused = true;
                throw new NotAllowed();
            }
            ParameterBag given = new(question.Name, FilledParameterFactory.Input(now));
            if (!string.IsNullOrEmpty(question.AppendToFrame))
            {
                DataFrame whole = context != null && context.ContainsKey(question.AppendToFrame) ? context[question.AppendToFrame].AsDataFrame : new DataFrame();
                foreach (IVariable v in now.Variables) whole.Variables.Add(v);
                given.AddInput(question.AppendToFrame, whole);
            }
            return given;
        }
        throw new NotSupportedException("no column passes the checks of " + question.Name);
    }

    private static int Latin(string factor, int i, int side) => 1 + (factor == "column" ? i % side : factor == "row" ? i / side : (i % side + i / side) % side);

    private static readonly MethodInfo validate = typeof(StatsDirect.Builtins.Nonparametric).Assembly
        .GetType("StatsDirect.TemplateProcessing.ValidationProcessor").GetMethod("Validate", BindingFlags.Static | BindingFlags.Public);

    private bool Passes(ITemplateProcessor processor, Parameter question, ParameterBag context, DataFrame frame)
    {
        if (question.Validators == null) return true;
        ParameterBag filled = new();
        if (context != null) foreach (string key in context.Keys) filled[key] = context[key];
        filled[question.Name] = FilledParameterFactory.Input(frame);
        foreach (Validator validator in question.Validators)
            if (!validator.HasTestIfTrueExpression || (bool)processor.Evaluate(validator.TestIfTrueExpression, filled))
                if (((ValidationResult)validate.Invoke(null, [this, validator.ValidatorName, question, filled, question.ValidationFailMessage])).Validity != Validity.Valid)
                    return false;
        return true;
    }

    private ParameterBag Frame2D(ITemplateProcessor processor, Frame2DParameter question, ParameterBag context)
    {
        int least = Math.Max(2, question.MinimumColumns(processor, context)), blocks = 2 + draw.Next(2), columns = Math.Min(question.MaximumColumns(processor, context), least + draw.Next(2)), length = 2 + draw.Next(3);
        DataFrame2D frame = new() { Name = "data" };
        List<string> said = [];
        for (int b = 0; b < blocks; b++)
        {
            IList<IVariable> block = new List<IVariable>();
            for (int c = 0; c < columns; c++)
                block.Add(new DoubleVariable(Column(question.ColumnsAreSameLength ? length : Math.Max(2, length - draw.Next(2))).Select(Cell).ToArray(), $"block {b + 1} column {c + 1}"));
            frame.Variables.Add(block);
            said.Add(string.Join(" | ", block.Select(v => string.Join(",", ((DoubleVariable)v).Data.Select(d => d.ToString("R", CultureInfo.InvariantCulture))))));
        }
        Said.Add(question.Name + " " + string.Join(" ~ ", said));
        return new ParameterBag(question.Name, FilledParameterFactory.Input(frame));
    }

    public Operation Operation { get; set; }
    public IDictionary<string, ParameterBag> SessionParametersPerOperation { get; } = new Dictionary<string, ParameterBag>();
    public ParameterBag SessionParametersAcrossOperations => new();
    public SDPreferences Preferences { get; } = DispatchProxy.Create<SDPreferences, PreferencesProxy>();
    public ParameterBag Amend(IFillable options, ParameterBag context) => context;
    public bool CanCombine(Parameter parameter) => false;
    public void Error(string message, string caption) => throw new Refusal(message);
    public void Warning(string message, string caption) { }
    public bool GetBoolean(string prompt, string title, bool initialValue, out bool cancelled) { cancelled = false; return initialValue; }
    public ParameterBag FillAndValidateCombinedParameters(ITemplateProcessor processor, ParameterBag context) => throw new NotSupportedException();
    public void PrepareParameter(ITemplateProcessor processor, Parameter parameter, ParameterBag context) { }
    public IScriptEngine GetScriptEngine(string language) => ScriptEngine.CanHandle(language) ? new ScriptEngine() : null;
    public List<DataFrame> Frames { get; } = [];
    public void OutputFrame(DataFrame frame, bool keepSelection, bool isFormulae, string missingIndicator, PaneAndPosition preferredOutputLocation, RelativePosition defaultPosition) => Frames.Add(frame);
    public object OutputReport(IRenderable renderable, Operation operation, object preferredOutputLocation, object run) => null;
    private static string Shown(double figure) => Math.Abs(figure) == double.MaxValue || double.IsNaN(figure) ? "*" : figure.ToString("R", CultureInfo.InvariantCulture);
    public string pval(double p) => Shown(p);
    public string pval_half(double p) => Shown(p);
    public string RoundU(double amount) => Shown(amount);
    public IProgressBar StartProgress(string operationDescription, bool provideProgress, bool display = true) => this;
    public void Finish() { }
    public bool Update(double fractionComplete) => false;
    public void Dispose() { }
}

/// <summary>What the program says when it refuses data, which the program would show in a box.</summary>
internal sealed class Refusal(string message) : Exception(message);

/// <summary>The preferences: six decimal places, and the default of everything else.</summary>
public class PreferencesProxy : DispatchProxy
{
    protected override object Invoke(MethodInfo method, object[] arguments)
    {
        switch (method.Name)
        {
            case "get_PDecimalPlaces":
            case "get_DisplayDecimalPlaces": return 6;
            case "get_DefaultConfidenceInterval": return 0.95;
            case "get_MaxRows": return 1048576;
        }
        Type type = method.ReturnType;
        return type == typeof(void) ? null : type.IsValueType ? Activator.CreateInstance(type) : null;
    }
}

/// <summary>The program does not let a selection with a blank cell pass.</summary>
internal sealed class NotAllowed : Exception;

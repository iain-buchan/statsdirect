using SpreadsheetGear.Windows.Forms;
using StatsDirect.Builtins;
using StatsDirect.Data;
using StatsDirect.Numerics;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;
using System.Reflection;
using System.Text.Json.Nodes;

// Use the document's own cell reader, local Tutor reader and selection processor.
// The worksheet retains the calculated value even where a signed rank would be spurious.
internal sealed class FormulaDifferences(WorkbookView view, IGetCells reader, ITemplateHost host, Action<bool, string> check)
{
    private static readonly MethodInfo Process = typeof(CellSelection).Assembly
        .GetType("StatsDirect.UI.CellArrayProcessor")!.GetMethod("ProcessCellArray", BindingFlags.Static | BindingFlags.Public)!;

    private DataFrame Acquire(int col, int first, int rows, DataAcquisitionMode mode = DataAcquisitionMode.NumericPreserveRows)
    {
        var selection = new CellSelection { LongestRowCount = rows };
        selection.ColumnSelections.Add(new CellColumnSelection(reader)
        {
            ColumnIndex = col, RowIndex = first, RowCount = rows, WorkbookPath = "arithmetic.xlsx", WorksheetName = "Sheet1"
        });
        return (DataFrame)Process.Invoke(null, [selection, mode, 0, false, false, 1, "data"])!;
    }

    private double[] Tutor(int col, int first, int last)
    {
        var options = new JsonObject { ["firstRow"] = first, ["lastRow"] = last, ["columns"] = new JsonArray(col) };
        var read = reader.GetType().GetMethod("LearningRead", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var result = (JsonObject)read.Invoke(reader, [options, null, false, false])!;
        return result["columns"]![0]!["values"]!.AsArray().Select(x => x!.GetValue<double>()).ToArray();
    }

    private static double[] Values(DataFrame frame) => ((DoubleVariable)frame.Variables[0]).Data;

    private ParameterBag Signed(DataFrame frame)
    {
        var input = new ParameterBag();
        input.AddInput("data", frame);
        input.AddInput("gamma", .95);
        return Nonparametric.RptWilcoxon(host, input).ParameterBag;
    }

    private static int Ranked(ParameterBag output) => Convert.ToInt32(output["non_0"].AsObject);

    private static readonly MethodInfo Prepare = typeof(StatsDirect.TemplateProcessing.TemplateProcessor)
        .GetMethod("PrepareMeasurements", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static void PrepareRanks(DataFrame frame) => Prepare.Invoke(null, [frame, true]);

    // Count sign assignments directly using twice the midrank as an integer weight.
    private static double ExactTail(int[,] data, int k, int n)
    {
        int[] values = Enumerable.Range(0, n).Select(i => data[k, i]).Where(x => x != 0).ToArray();
        long[] ways = new long[values.Length * (values.Length + 1) + 1];
        ways[0] = 1;
        int positive = 0;
        foreach (int x in values)
        {
            int rank = 1 + values.Sum(y => Math.Sign(Math.Abs(x) - Math.Abs(y)) + 1);
            if (x > 0) positive += rank;
            for (int i = ways.Length - 1; i >= rank; i--) ways[i] += ways[i - rank];
        }
        int cutoff = Math.Min(positive, ways.Length - 1 - positive);
        return Math.Min(1, Math.ScaleB(ways.Take(cutoff + 1).Sum(), 1 - values.Length));
    }

    private void RequireReview(DataFrame frame, string label)
    {
        bool refused = false;
        try { Signed(frame); }
        catch (TemplateOperationCancelledException ex)
        {
            refused = ex.ShouldShowError && ex.Message.Contains("ROUND", StringComparison.OrdinalIgnoreCase);
        }
        check(refused, $"{label} requests an explicit rounding decision in signed ranks");
    }

    internal void CheckSubtraction(double residue)
    {
        foreach (int col in new[] { 4, 5, 6, 7, 11, 12 })
        {
            string label = $"{(char)('A' + col)}2 at {residue:R}";
            double expected = col switch { 11 => -residue, 12 => 9 * residue, _ => residue };
            double[] raw = reader.GetCellValues(col, 0, 6).Item1;
            check(raw[0] == expected && Tutor(col, 2, 2).Single() == expected, $"{label} retained by both local readers");
            if (col == 12) continue; // This column contains only the multiplied remainder.
            var frame = Acquire(col, 1, 6);
            check(Values(frame).SequenceEqual(raw), $"{label} retained by the matched selection");
            if (residue <= 1e-9 * raw.Max(Math.Abs))
            {
                var result = Signed(frame);
                var limits = ((IList<ParameterBag>)result["*conf"].AsObject)[0];
                check(Ranked(result) == 5 && result["p_2"].AsDouble == .0625 && limits["from"].AsDouble == 0,
                    $"{label} contributes zero to Walsh limits and no extra sign");
            }
            else RequireReview(frame, label);
            check(Values(frame).SequenceEqual(raw), $"{label} leaves the acquired data intact");
        }
        foreach (int col in new[] { 9, 10 })
        {
            var frame = Acquire(col, 1, 6);
            var result = Signed(frame);
            check(Ranked(result) == 6 && result["p_2"].AsDouble == .03125 && Tutor(col, 2, 2).Single() == residue,
                $"The genuine difference in {(char)('A' + col)}2 at {residue:R} retains its sign");
        }
    }

    internal void CheckSelection()
    {
        view.GetLock();
        try
        {
            var cells = view.ActiveWorksheet.Cells;
            cells["A1"].EntireRow.Hidden = false;
            cells["A2"].EntireRow.Hidden = false;
            cells["T1"].Value = "Difference";
            cells["T2"].Value = 1.0;
            cells["T3"].Value = 100000.0;
            cells["T3"].EntireRow.Hidden = true;
            // T4 is blank. T5 and T6 are identical in binary, only T6 is a subtraction.
            cells["T5"].Value = Math.ScaleB(1, -33);
            cells["T6"].Formula = "=(300000.2+300000.4-600000.6)";
            for (int row = 7; row <= 10; row++) cells["T" + row].Value = row - 5;
            cells["U1"].Value = 1.0;
            for (int row = 2; row <= 26; row++) cells["U" + row].Formula = $"=U{row - 1}/2";
            for (int row = 1; row <= 6; row++) cells["V" + row].Formula = "=(300000.2+300000.4-600000.6)";
        }
        finally { view.ReleaseLock(); }
        var mixed = Acquire(19, 0, 10);
        double tiny = Math.ScaleB(1, -33);
        check(Values(mixed).SequenceEqual(new[] { 1, Constant.MISSING, tiny, tiny, 2, 3, 4, 5 }),
            "A heading, hidden measurement and blank row keep both near-zero positions aligned");
        var signed = Signed(mixed);
        check(Ranked(signed) == 6 && signed["p_2"].AsDouble == .03125 && signed["wilcoxonRows0"].AsString == "3",
            "Only the calculated remainder is excluded from the seven signs");
        var split = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.GridSelectionProcessor")!
            .GetMethod("BuildGroupsByIdentifier", BindingFlags.Static | BindingFlags.NonPublic)!;
        var ids = new ClassifierVariable { Data = new double[8] };
        ids.Groups.Add(new StatsDirect.Data.Group("All", 0) { NBin = 8 });
        var grouped = (DataFrame)split.Invoke(null, [ids, mixed.Variables[0], DataAcquisitionMode.NumericPreserveRows, null])!;
        check(Signed(grouped)["wilcoxonRows0"].AsString == "3", "A single group retains the visible formula row");
        mixed.Variables.Add(new DoubleVariable(new double[8], "Reference"));
        var paired = Signed(mixed);
        check(Ranked(paired) == 6 && paired["p_2"].AsDouble == .03125 && paired["wilcoxonRows0"].AsString == "3",
            "A column of zeros gives the same answer as supplying differences alone");
        var reversed = new DataFrame(mixed.Variables[1]);
        reversed.Variables.Add(mixed.Variables[0]);
        var reverse = Signed(reversed);
        check(Ranked(reverse) == 6 && reverse["p_2"].AsDouble == .03125 && reverse["wilcoxonRows0"].AsString == "3",
            "Reversing the columns preserves the two-sided answer");
        ((DoubleVariable)mixed.Variables[1]).Data[0] = .5;
        RequireReview(mixed, "A mixed pair with a possible remainder opposite a zero");
        ((DoubleVariable)mixed.Variables[1]).Data[3] = .25;
        check(Ranked(Signed(mixed)) == 7 && !Signed(mixed).ContainsKey("wilcoxonRows0"),
            "A genuine pair of columns keeps the established matched analysis");
        view.GetLock();
        try { view.ActiveWorksheet.Cells["A3"].EntireRow.Hidden = false; }
        finally { view.ReleaseLock(); }
        var only = Acquire(21, 0, 6);
        check(Values(only).SequenceEqual(Enumerable.Repeat(tiny, 6)) && Tutor(21, 1, 6).SequenceEqual(Values(only)),
            "A column of formula remainders stays readable");
        RequireReview(only, "A column of remainders");
        var halves = Acquire(20, 0, 26);
        var expected = Enumerable.Range(0, 26).Select(i => Math.ScaleB(1, -i)).ToArray();
        check(Values(halves).SequenceEqual(expected) && Tutor(20, 1, 26).SequenceEqual(expected) && Ranked(Signed(halves)) == 26,
            "Twenty-five successive halvings keep every observation and every sign");
        double boundary = tiny * 1e9;
        view.GetLock();
        try
        {
            var cells = view.ActiveWorksheet.Cells;
            cells["W1"].Formula = cells["X1"].Formula = "=T6";
            for (int row = 2; row <= 5; row++)
                cells["W" + row].Value = cells["X" + row].Value = row * .01;
            cells["W6"].Value = boundary;
            cells["X6"].Value = Math.BitDecrement(Math.BitDecrement(boundary));
        }
        finally { view.ReleaseLock(); }
        check(Ranked(Signed(Acquire(22, 0, 6))) == 5, "A formula remainder at one billionth of the scale counts as zero");
        RequireReview(Acquire(23, 0, 6), "A formula remainder just above one billionth of the scale");
        view.GetLock();
        try { view.ActiveWorksheet.Cells["W1"].Formula = "=IFERROR(N(T6),99)"; }
        finally { view.ReleaseLock(); }
        check(Ranked(Signed(Acquire(22, 0, 6))) == 5, "Nested wrappers preserve the original formula remainder");
        foreach (string formula in new[] { "=ABS(T5)", "=IF(TRUE,T5,0)", "=SUM(T5)", "=ROUND(T5,15)", "=IF(T5=\"\",\"\",T5)",
            "=T5-0", "=T5-Y1", "=0-T5", "=T5*2-0", "=(T5-Y1)", "=T5-Y2" })
        {
            view.GetLock();
            try
            {
                view.ActiveWorksheet.Cells["Y1"].Value = 0.0;
                view.ActiveWorksheet.Cells["Y2"].Value = -tiny;
                view.ActiveWorksheet.Cells["W1"].Formula = formula;
            }
            finally { view.ReleaseLock(); }
            var supplied = Acquire(22, 0, 6);
            PrepareRanks(supplied);
            var actual = Signed(supplied);
            check(Ranked(actual) == 6 && actual["p_2"].AsDouble == (formula == "=0-T5" ? .0625 : .03125),
                $"A genuine small reading in {formula} keeps its sign");
        }

        foreach (string formula in new[] { "=2^(-34)", "=-2^(-34)", "=IFERROR(N(2^(-54)),99)", "=-POWER(2,-58)", "=1/(2^34)", "=(2^-33)/2" })
        {
            view.GetLock();
            try { view.ActiveWorksheet.Cells["W1"].Formula = formula; }
            finally { view.ReleaseLock(); }
            var frame = Acquire(22, 0, 6);
            PrepareRanks(frame);
            var output = Signed(frame);
            check(Ranked(output) == 6 && output["p_2"].AsDouble == (Values(frame)[0] < 0 ? .0625 : .03125),
                $"A literal power in {formula} keeps its measured sign");
        }

        foreach (string expression in new[] { "((1+2^(-49))-1)", "((1+POWER(2,-49))-1)", "(1+Y2-1)" })
        {
            view.GetLock();
            try
            {
                var cells = view.ActiveWorksheet.Cells;
                cells["Y2"].Value = Math.ScaleB(1, -49);
                cells["W1"].Formula = "=" + expression;
                cells["X1"].Formula = "=IFERROR(N(W1),99)";
            }
            finally { view.ReleaseLock(); }
            foreach (int col in new[] { 22, 23 })
            {
                var frame = Acquire(col, 0, 6);
                PrepareRanks(frame);
                check(Values(frame)[0] == Math.ScaleB(1, -49), "An intentional small increment retains its exact worksheet value");
                RequireReview(frame, expression);
            }
        }

        // A zero in a precedent need not make the final result zero.
        view.GetLock();
        try
        {
            var cells = view.ActiveWorksheet.Cells;
            cells["Y1"].Formula = "=(1100000000.2+1100000000.4-2200000000.6)";
            cells["W1"].Formula = "=(0.00000095367431640625-Y1)";
            cells["X1"].Formula = "=2^-42/Y1";
            for (int i = 1; i <= 5; i++) cells[i, 22].Value = cells[i, 23].Value = 1000d * i;
        }
        finally { view.ReleaseLock(); }
        foreach (int col in new[] { 22, 23 })
        {
            var frame = Acquire(col, 0, 6);
            PrepareRanks(frame);
            check(Values(frame)[0] == Math.ScaleB(1, -21), "A new operation on the remainder retains its result");
            RequireReview(frame, "Subtraction from a different value or division by a remainder");
        }

        foreach (int sign in new[] { 1, -1 })
        {
            view.GetLock();
            try
            {
                var cells = view.ActiveWorksheet.Cells;
                cells["A1"].Value = sign > 0 ? 9.00000000000001 : 9;
                cells["B1"].Value = sign > 0 ? 9 : 9.00000000000001;
                for (int row = 1; row <= 6; row++)
                {
                    if (row > 1)
                    {
                        cells["A" + row].Value = (double)row - 1;
                        cells["B" + row].Value = 0.0;
                    }
                    cells["C" + row].Formula = $"=(A{row}-B{row})";
                    cells["D" + row].Formula = $"=ABS(A{row}-B{row})";
                    cells["E" + row].Formula = $"=IFERROR(N(C{row}),99)";
                    cells["F" + row].Formula = $"=C{row}/2";
                    cells["G" + row].Formula = $"=A{row}";
                    cells["H" + row].Formula = $"=N(A{row})";
                    cells["I" + row].Formula = $"=ABS(A{row})";
                    cells["J" + row].Formula = $"=(G{row}-B{row})";
                    cells["K" + row].Formula = $"=(H{row}-B{row})";
                    cells["L" + row].Formula = $"=(I{row}-B{row})";
                }
            }
            finally { view.ReleaseLock(); }
            foreach (int col in new[] { 2, 3, 4, 5, 9, 10, 11 })
            {
                var data = Acquire(col, 0, 6);
                double original = Values(data)[0];
                PrepareRanks(data);
                var result = Signed(data);
                check(original != 0 && Values(data)[0] == original && Ranked(result) == 6 &&
                      result["p_2"].AsDouble == (col == 3 || sign > 0 ? .03125 : .0625),
                    $"An explicit difference in the last figure retains its sign in column {col + 1}, sign {sign}");
            }
        }
    }

    internal void CheckOrdinarySheets()
    {
        var random = new System.Random(20270102);
        const int n = 30;
        var nearZero = new int[4];
        // Integer tenths give an independent calculation in twentieths. The first
        // row is deliberately balanced. The rest of B is balanced around its mean.
        for (int sample = 0; sample < 60; sample++)
        {
            var input = new object[n, 5];
            var expected = new int[4, n];
            int mean = random.Next(10, 80);
            int b = 1;
            for (int i = 0; i < n; i++)
            {
                if (i != 0) b = i % 2 == 1 ? 2 * mean - b : i == 2 ? mean : random.Next(1, 2 * mean);
                int c = i == 0 ? 2 : random.Next(1, 100);
                int d = i == 0 ? 3 : random.Next(1, 100);
                int e = i == 0 ? 0 : random.Next(1, 100);
                input[i, 0] = (double)i + 1;
                input[i, 1] = b / 10.0;
                input[i, 2] = c / 10.0;
                input[i, 3] = d / 10.0;
                input[i, 4] = e / 10.0;
                expected[0, i] = expected[1, i] = b + c - d - e;
                expected[2, i] = Math.Abs(expected[0, i]);
                expected[3, i] = 2 * (b - mean);
            }

            view.GetLock();
            try
            {
                var cells = view.ActiveWorksheet.Cells;
                cells["A2:E31"].Value = input;
                if (sample == 0)
                {
                    for (int r = 2; r <= n + 1; r++)
                    {
                        cells["F" + r].Formula = $"=IF(B{r}=\"\",\"\",(B{r}+C{r})/2-(D{r}+E{r})/2)";
                        cells["G" + r].Formula = $"=IF(B{r}=\"\",\"\",AVERAGE(B{r}:C{r})-AVERAGE(D{r}:E{r}))";
                        cells["H" + r].Formula = $"=ABS((B{r}+C{r})/2-(D{r}+E{r})/2)";
                        cells["I" + r].Formula = $"=IF(B{r}=\"\",\"\",B{r}-AVERAGE(B$2:B$31))";
                    }
                }
            }
            finally { view.ReleaseLock(); }

            var x = Acquire(0, 1, n);
            for (int k = 0; k < 4; k++)
            {
                int col = k + 5;
                string label = $"sheet {sample + 1}, {(char)('A' + col)}2:{(char)('A' + col)}31";
                var single = Acquire(col, 1, n, DataAcquisitionMode.NumericReplaceMissing);
                var y = Acquire(col, 1, n);
                double[] numbers = Values(y);
                if (numbers.Length != n || !numbers.SequenceEqual(Values(single)) || !numbers.SequenceEqual(Tutor(col, 2, n + 1)))
                    throw new InvalidOperationException($"{label} differs between the general, matched and local Tutor readers");
                var copied = new object[n, 1];
                for (int i = 0; i < n; i++) copied[i, 0] = numbers[i];
                int ranked = 0;
                double sum = 0, squares = 0, xy = 0;
                for (int i = 0; i < n; i++)
                {
                    double reference = expected[k, i] / 20.0;
                    if (!double.IsFinite(numbers[i]) || Math.Abs(numbers[i] - reference) > 1e-12)
                        throw new InvalidOperationException($"{label} disagrees with integer arithmetic on observation {i + 1}");
                    if (reference != 0) ranked++;
                    else if (numbers[i] != 0) nearZero[k]++;
                    sum += reference;
                    squares += reference * reference;
                    xy += (i + 1 - (n + 1) / 2.0) * reference;
                }

                // Match the template processor's acquisition step on the separate frames.
                Rounding.SettleReadings([Values(single)], Array.Empty<double[]>());
                Rounding.SettleReadings([numbers], Array.Empty<double[]>());
                var tInput = new ParameterBag();
                tInput.AddInput("data", single);
                tInput.AddInput("population-mean", 0.0);
                tInput.AddInput("gamma", .95);
                var t = Parametric.RptTSingle(tInput).ParameterBag;
                double expectedT = sum / Math.Sqrt((n * squares - sum * sum) / (n - 1));
                var regression = new ParameterBag();
                regression.AddInput("x", x);
                regression.AddInput("y", y);
                regression.AddInput("gamma", .95);
                var fit = Regress.RptSimpleLinearRegression(regression).ParameterBag;
                double slope = 12 * xy / (n * (n * n - 1));
                var supplied = Acquire(col, 1, n);
                PrepareRanks(supplied);
                int marked = Values(supplied).Where((value, i) => value != 0 && expected[k, i] == 0).Count();
                var ranks = Signed(supplied);
                if ((marked > 0) != ranks.ContainsKey("wilcoxonZeroCount") ||
                    marked > 0 && ranks["wilcoxonZeroCount"].AsDouble != marked ||
                    Math.Abs(ranks["p_2"].AsDouble - ExactTail(expected, k, n)) > 1e-12)
                    throw new InvalidOperationException($"{label} signed ranks disagree with the zero positions or exact two-sided probability");
                if (Convert.ToInt32(t["size"].AsObject) != n || !(Math.Abs(t["t"].AsDouble - expectedT) < 1e-10)
                    || !(Math.Abs(fit["slope"].AsDouble - slope) < 1e-12) || Ranked(ranks) != ranked
                    || k == 2 && ranks["p_2"].AsDouble != Math.ScaleB(1, 1 - ranked))
                    throw new InvalidOperationException($"{label} t, slope, signed count or positive-only tail disagrees with exact decimal data");

                // The same results pasted as values, written by a data function or read from a file
                view.GetLock();
                try { view.ActiveWorksheet.Cells["N2:N31"].Value = copied; }
                finally { view.ReleaseLock(); }
                var pasted = Acquire(13, 1, n);
                double[] originals = Values(pasted).ToArray();
                PrepareRanks(pasted);
                var again = Signed(pasted);
                if (!Values(pasted).SequenceEqual(originals) || Ranked(again) != originals.Count(v => v != 0) ||
                    Ranked(again) != ranked && !again["sample_2"].AsObject.ToString()!.Contains("precision"))
                    throw new InvalidOperationException($"{label} pasted readings lost a sign or lacked the precision caution");
            }
        }
        for (int k = 0; k < nearZero.Length; k++)
            check(nearZero[k] > 0, $"Formula {(char)('F' + k)} passed all 60 thirty-row worksheets with {nearZero[k]} nonzero rounding remainders");
    }

    /// <summary>Two calculated changes for each person, compared as pairs. Zero beside the remainder of a subtraction is an equal pair.</summary>
    internal void CheckChanges()
    {
        const int n = 30;
        var random = new System.Random(20270102);
        int beside = 0;
        for (int sample = 0; sample < 40; sample++)
        {
            var input = new object[n, 8];
            var whole = new object[n, 2];
            for (int i = 0; i < n; i++)
            {
                int level = random.Next(60, 80);
                var v = Enumerable.Range(0, 8).Select(_ => level + random.Next(-1, 2)).ToArray();
                for (int j = 0; j < 8; j++) input[i, j] = v[j] / 10.0;
                whole[i, 0] = (double)(v[0] + v[1] - v[2] - v[3]);
                whole[i, 1] = (double)(v[4] + v[5] - v[6] - v[7]);
            }
            view.GetLock();
            try
            {
                var cells = view.ActiveWorksheet.Cells;
                cells["A2:H31"].Value = input;
                cells["K2:L31"].Value = whole;
                cells["I2:I31"].Formula = "=IF(A2=\"\",\"\",(A2+B2)/2-(C2+D2)/2)";
                cells["J2:J31"].Formula = "=IF(E2=\"\",\"\",(E2+F2)/2-(G2+H2)/2)";
            }
            finally { view.ReleaseLock(); }

            ParameterBag Ranks(int col)
            {
                var pair = Acquire(col, 1, n);
                pair.Variables.Add(Acquire(col + 1, 1, n).Variables[0]);
                double[] a = Values(pair), b = ((DoubleVariable)pair.Variables[1]).Data;
                beside += Enumerable.Range(0, n).Count(i => (a[i] == 0) != (b[i] == 0) && Math.Abs(a[i] - b[i]) < 1e-12);
                PrepareRanks(pair);
                return Signed(pair);
            }
            var calculated = Ranks(8);
            var exact = Ranks(10);
            if (Ranked(calculated) != Ranked(exact) || calculated["p_2"].AsDouble != exact["p_2"].AsDouble)
                throw new InvalidOperationException($"Changes, sheet {sample + 1}: {Ranked(calculated)} signed ranks, {Ranked(exact)} as whole numbers");
        }
        check(beside > 0, $"Two columns of calculated changes agree with whole numbers on 40 worksheets, {beside} zeros beside a remainder");
    }
}

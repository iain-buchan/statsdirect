using SpreadsheetGear;
using StatsDirect.Builtins;
using StatsDirect.Templates;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace StatsDirect.UI;

internal sealed record MeasurementDistributionDiagnostics(int Count, double? ShapiroWilkW, double? ShapiroWilkP)
{
    internal const int LargeSampleThreshold = 100;
}

internal sealed record IndependentSampleDiagnostics(
    MeasurementDistributionDiagnostics First, MeasurementDistributionDiagnostics Second);

internal sealed record PairedDifferenceDiagnostics(
    int Count, double? ShapiroWilkW, double? ShapiroWilkP,
    bool HasVariation, bool HasPotentialOutlier, bool HasSkewSignal, PairedDifferenceShape Shape = null)
{
    /// <summary>
    /// Why a sample of at most 100 differences shows no Shapiro–Wilk result: too few differences or no variation, or,
    /// with at least three varying differences, a calculation that failed (their range can overflow, for example).
    /// </summary>
    internal string ShapiroWilkUnavailable => Count >= 3 && HasVariation
        ? "Shapiro–Wilk could not be calculated for these differences."
        : "Shapiro–Wilk needs at least three finite differences with some variation.";
}

internal sealed record PairedDifferenceShape(
    double LowerQuartile, double UpperQuartile, double? Skewness, double? ExcessKurtosis, int FarOutCount)
{
    internal bool HasHeavyTails => ExcessKurtosis >= 2.0;
}

internal partial class frmSpreadsheetGear
{
    internal PairedDifferenceDiagnostics CheckSelectedPairedDifferences()
    {
        var (differences, min, max) = ReadPairedDifferences();
        return SummarizePaired(differences, min, max);
    }

    private (List<double> Values, double Min, double Max) ReadPairedDifferences()
    {
        var differences = new List<double>();
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        ReadSelectedMeasurementRows(PairSelectionError, (before, after) =>
        {
            if (RunRecord.Missing(before) || RunRecord.Missing(after)) return;
            double difference = before - after;
            if (RunRecord.Missing(difference))
                throw new InvalidOperationException("A paired difference is too large to check. Rescale the measurements and try again.");
            differences.Add(difference);
            min = Math.Min(min, difference);
            max = Math.Max(max, difference);
        });
        return (differences, min, max);
    }

    // This payload goes only to the local decision card. For a large selection send bin counts,
    // so the size of the chart and its WebView message is bounded.
    internal JsonObject SelectedPairedDifferencePlot()
    {
        var (values, min, max) = ReadPairedDifferences();
        if (values.Count == 0) throw new InvalidOperationException("Select at least one complete pair to plot.");
        var selection = workbookView.WithLock(SelectedColumnPair) ?? throw new InvalidOperationException(PairSelectionError);
        string Title(int column)
        {
            var selected = new CellColumnSelection(this) { ColumnIndex = column, RowIndex = selection.Row, RowCount = 1 };
            string title = selected.ColumnTitle;
            return title == ((IGetCells)this).GetColumnTitle(column) ? Utilities.Formatting.ToExcelColumnName(column) : title;
        }
        string first = Title(selection.Left), second = Title(selection.Right);
        if (string.Equals(first, second, StringComparison.OrdinalIgnoreCase))
        {
            first += " (" + Utilities.Formatting.ToExcelColumnName(selection.Left) + ")";
            second += " (" + Utilities.Formatting.ToExcelColumnName(selection.Right) + ")";
        }
        var plot = new JsonObject {
            ["first"] = first, ["second"] = second,
            ["count"] = values.Count, ["min"] = min, ["max"] = max
        };
        if (values.Count <= MeasurementDistributionDiagnostics.LargeSampleThreshold)
            plot["values"] = new JsonArray(values.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());
        else
        {
            var bins = new int[min == max ? 1 : 16];
            double span = max - min;
            foreach (double value in values)
            {
                double fraction = min == max ? 0 : double.IsInfinity(span)
                    ? (value * 0.5 - min * 0.5) / (max * 0.5 - min * 0.5) : (value - min) / span;
                bins[Math.Clamp((int)(fraction * bins.Length), 0, bins.Length - 1)]++;
            }
            plot["bins"] = new JsonArray(bins.Select(n => (JsonNode)JsonValue.Create(n)).ToArray());
        }
        return plot;
    }

    internal IndependentSampleDiagnostics CheckSelectedIndependentSamples()
    {
        var first = new MeasurementAccumulator();
        var second = new MeasurementAccumulator();
        ReadSelectedMeasurementRows("Select the two visible sample columns, over the same rows.", (left, right) =>
        {
            if (!RunRecord.Missing(left)) first.Add(left);
            if (!RunRecord.Missing(right)) second.Add(right);
        });
        return new IndependentSampleDiagnostics(first.Summarize(), second.Summarize());
    }

    /// <summary>
    /// How many of the selected, visible columns hold a number in the selected rows that are in use. It is counted on this
    /// computer and sent nowhere. The size and distribution card compares two sets of measurements: with three or more such
    /// columns selected it does not apply (Iain, 20 December 2026: four selected columns of matched measurements were given
    /// the paired t test). The count stops at <paramref name="limit"/>. Zero while the worksheet cannot be read.
    /// </summary>
    internal int CountSelectedMeasurementColumns(int limit = 32) => workbookView.WithLock(() =>
    {
        try { CheckWorksheetAnalysisReady(); }
        catch (InvalidOperationException) { return 0; }
        // Not the cell where the cursor stood before ranges were added to it with Ctrl (SelectedAreas), here and below
        IList<IRange> areas = SelectedAreas.Of(workbookView.RangeSelection);
        IRange used = workbookView.ActiveWorksheet.UsedRange;
        var counted = new HashSet<int>();
        int count = 0;
        for (int index = 0; index < areas.Count && count < limit; index++)
        {
            IRange area = areas[index];
            int first = Math.Max(area.Row, used.Row), last = Math.Min(area.Row + area.RowCount, used.Row + used.RowCount) - 1;
            int left = Math.Max(area.Column, used.Column), right = Math.Min(area.Column + area.ColumnCount, used.Column + used.ColumnCount) - 1;
            for (int column = left; first <= last && column <= right && count < limit; column++)
                if (counted.Add(column) && !IsHiddenColumn(column) && HoldsNumber(column, first, last)) count++;
        }
        return count;
    });

    private bool HoldsNumber(int column, int first, int last)
    {
        const int batchSize = 8192;
        IGetCells grid = this;
        for (int start = first; start <= last; start += batchSize)
        {
            var read = grid.ReadNumericCells(column, start, Math.Min(last, start + batchSize - 1));
            // A number written in a way that StatsDirect cannot read is still meant as a measurement.
            if (read.Misplaced is { Count: > 0 }) return true;
            for (int row = 0; row < read.VisibleRows; row++)
                if (!RunRecord.Missing(read.Values[row])) return true;
        }
        return false;
    }

    /// <summary>
    /// The number of columns that the selection spans, which its address alone gives, for the assistant: it is told the
    /// address in any case. Null for whole rows, where the address names no columns.
    /// </summary>
    internal int? SelectedColumnSpan() => workbookView.WithLock(() =>
    {
        IList<IRange> areas = SelectedAreas.Of(workbookView.RangeSelection);
        var columns = new HashSet<int>();
        for (int index = 0; index < areas.Count; index++)
        {
            IRange area = areas[index];
            if (area.ColumnCount >= workbookView.ActiveWorksheet.Cells.ColumnCount) return (int?)null;
            for (int column = area.Column; column < area.Column + area.ColumnCount; column++) columns.Add(column);
        }
        return columns.Count;
    });

    /// <summary>
    /// What stands out when one of the two selected columns may not hold measurements, beside one that does: no numbers
    /// (group labels), a few repeated whole numbers (group codes), or the whole numbers in order (row numbers or
    /// identifiers). StatsDirect's comparisons take a column of measurements for each group, so such a pair would be
    /// compared as if both were measurements. It is worked out on this computer, shown on the size and distribution card
    /// only, and sent nowhere. Null when the selection is not two columns or nothing stands out.
    /// </summary>
    internal string SelectedMeasurementLayoutCaution()
    {
        ColumnProfile first = new(), second = new();
        try { ReadSelectedMeasurementRows("", (left, right) => { first.Add(left); second.Add(right); }); }
        catch (InvalidOperationException) { return null; }
        return first.Caution(1, second) ?? second.Caution(2, first);
    }

    private sealed class ColumnProfile
    {
        private const int MostCodes = 4, FewestForCodes = 6, MostDistinctKept = 7;
        private readonly SortedSet<double> distinct = [];
        private int count;
        private bool whole = true, inOrder = true;
        private double start, last;

        internal void Add(double value)
        {
            if (RunRecord.Missing(value)) return;
            if (count == 0) start = value;
            else if (value != last + 1) inOrder = false;
            last = value;
            count++;
            if (value != Math.Floor(value)) whole = false;
            if (distinct.Count < MostDistinctKept) distinct.Add(value);
        }

        /// <summary>Not whole numbers, or more different values than a set of codes would have.</summary>
        private bool LooksMeasured => count > 0 && (!whole || distinct.Count >= MostDistinctKept);

        internal string Caution(int position, ColumnProfile other)
        {
            const string split = " This card compares two columns of measurements. To make a column for each group, use Split Combined Groups, under Organizing on the Data menu. Or type your question below.";
            if (count == 0)
                return other.count >= 3 ? $"Column {position} holds no numbers, so it may hold group labels and not measurements." + split : null;
            // One value alone says nothing of groups.
            if (whole && distinct.Count is >= 2 and <= MostCodes && count >= FewestForCodes && count >= 3 * distinct.Count && other.LooksMeasured)
                return $"Column {position} holds only the values {List(distinct.Select(Whole).ToArray())}, so it may hold group codes and not measurements." + split;
            if (whole && inOrder && count >= FewestForCodes && !(other.whole && other.inOrder))
                return $"Column {position} holds the whole numbers {Whole(start)} to {Whole(last)} in order, so it may hold row numbers or identifiers and not measurements."
                    + " This card compares two columns of measurements: select the two columns to compare.";
            return null;
        }

        private static string Whole(double value) => value.ToString("0", System.Globalization.CultureInfo.CurrentCulture);

        private static string List(string[] items) => items.Length == 1 ? items[0] : string.Join(", ", items[..^1]) + " and " + items[^1];
    }

    private const string PairSelectionError = "Select two visible columns of matched measurements, over the same rows.";

    /// <summary>
    /// The two selected columns of measurements, the left one first: one range of two columns, or two single columns chosen
    /// separately (Ctrl+click) over the same rows, in whichever order they were chosen. Null for any other selection and
    /// when either column is hidden. Call it under the workbook's lock.
    /// </summary>
    private (int Left, int Right, int Row, int RowCount)? SelectedColumnPair()
    {
        IList<IRange> areas = SelectedAreas.Of(workbookView.RangeSelection);
        IRange selection = areas[0];
        if (areas.Count == 1)
            return selection.ColumnCount == 2 && !IsHiddenColumn(selection.Column) && !IsHiddenColumn(selection.Column + 1)
                ? (selection.Column, selection.Column + 1, selection.Row, selection.RowCount) : null;
        if (areas.Count != 2) return null;
        IRange one = areas[0], other = areas[1];
        if (one.ColumnCount != 1 || other.ColumnCount != 1 || one.Column == other.Column
            || one.Row != other.Row || one.RowCount != other.RowCount
            || IsHiddenColumn(one.Column) || IsHiddenColumn(other.Column)) return null;
        return (Math.Min(one.Column, other.Column), Math.Max(one.Column, other.Column), one.Row, one.RowCount);
    }

    private void ReadSelectedMeasurementRows(string selectionError, Action<double, double> collect) => workbookView.WithLock(() =>
    {
        CheckWorksheetAnalysisReady();
        if (SelectedColumnPair() is not { } selection) throw new InvalidOperationException(selectionError);

        IRange used = workbookView.ActiveWorksheet.UsedRange;
        int first = Math.Max(selection.Row, used.Row);
        int last = Math.Min(selection.Row + selection.RowCount, used.Row + used.RowCount) - 1;
        IGetCells grid = this;

        // Both columns use the native numeric reader and the same visible row bounds.
        // A missing value in either column cannot shift the other column for paired calculations.
        const int batchSize = 8192;
        for (int start = first; start <= last; start += batchSize)
        {
            int end = Math.Min(last, start + batchSize - 1);
            var (left, rows) = grid.GetCellValues(selection.Left, start, end);
            var (right, _) = grid.GetCellValues(selection.Right, start, end);
            for (int row = 0; row < rows; row++)
                collect(left[row], right[row]);
        }
    });

    private sealed class MeasurementAccumulator
    {
        private readonly List<double> smallSample = new(MeasurementDistributionDiagnostics.LargeSampleThreshold);
        private int count;

        internal void Add(double value)
        {
            count++;
            if (count <= MeasurementDistributionDiagnostics.LargeSampleThreshold)
                smallSample.Add(value);
        }

        internal MeasurementDistributionDiagnostics Summarize()
        {
            var normality = count <= MeasurementDistributionDiagnostics.LargeSampleThreshold
                ? Parametric.ShapiroWilkDiagnostics(smallSample.ToArray()) : null;
            return new MeasurementDistributionDiagnostics(count, normality?.W, normality?.P);
        }
    }

    private static PairedDifferenceDiagnostics SummarizePaired(List<double> differences, double minimum, double maximum)
    {
        int count = differences.Count;
        bool hasVariation = maximum > minimum;
        if (!hasVariation)
            return new PairedDifferenceDiagnostics(count, null, null, false, false, false);

        bool large = count > MeasurementDistributionDiagnostics.LargeSampleThreshold;
        var sample = differences.ToArray();
        var normality = large ? null : Parametric.ShapiroWilkDiagnostics(sample);
        if (count < 4)
            return new PairedDifferenceDiagnostics(count, normality?.W, normality?.P, true, false, false);

        Array.Sort(sample);
        double lowerQuartile = InterpolatedQuartile(sample, 0.25);
        double upperQuartile = InterpolatedQuartile(sample, 0.75);
        double lower = lowerQuartile, upper = upperQuartile;

        // Rescale extreme data only for the comparisons and moments. Keep the reported quartiles in the original units.
        double span = maximum - minimum;
        if (double.IsInfinity(span))
        {
            double scale = Math.Max(Math.Abs(minimum), Math.Abs(maximum));
            for (int i = 0; i < sample.Length; i++) sample[i] /= scale;
            lower = InterpolatedQuartile(sample, 0.25);
            upper = InterpolatedQuartile(sample, 0.75);
        }
        else if (large && double.IsSubnormal(span))
        {
            for (int i = 0; i < sample.Length; i++) sample[i] = (sample[i] - minimum) / span;
            lower = InterpolatedQuartile(sample, 0.25);
            upper = InterpolatedQuartile(sample, 0.75);
        }
        double iqr = upper - lower;

        Parametric.normality_sk(sample, 0, count, out _, out _, out double skewness, out double kurtosis, out _, out _, out _, out _, out _, out _);
        bool skew = !RunRecord.Missing(skewness) && Math.Abs(skewness) >= 1.0;
        if (!large)
        {
            bool outlier = false;
            if (count >= PairedOutlierFence.MinimumPairs)
            {
                double multiplier = PairedOutlierFence.Multiplier(count);
                outlier = (lower - sample[0]) / multiplier > iqr || (sample[^1] - upper) / multiplier > iqr;
            }
            return new PairedDifferenceDiagnostics(count, normality?.W, normality?.P, true, outlier, skew);
        }

        int left = 0, right = count - 1;
        while (left <= right && (lower - sample[left]) / 3.0 > iqr) left++;
        while (right >= left && (sample[right] - upper) / 3.0 > iqr) right--;
        int farOut = left + (count - 1 - right);
        var shape = new PairedDifferenceShape(lowerQuartile, upperQuartile, RunRecord.Missing(skewness) ? null : skewness,
            RunRecord.Missing(kurtosis) ? null : kurtosis - 3.0, farOut);
        // Require at least 0.1% of pairs outside the outer fences so the warning does not depend on seeing just one point in a very large sample.
        return new PairedDifferenceDiagnostics(count, null, null, true, farOut * 1000L >= count, skew, shape);
    }

    private static double InterpolatedQuartile(double[] sorted, double fraction)
    {
        // Match the StatsDirect boxplot's conventional p(n + 1) quantile, using zero-based positions here.
        double position = Math.Clamp(fraction * (sorted.Length + 1) - 1.0, 0.0, sorted.Length - 1);
        int lower = (int)position;
        double remainder = position - lower;
        double first = sorted[lower];
        if (remainder == 0.0) return first;
        double next = sorted[lower + 1];
        double gap = next - first;
        return double.IsInfinity(gap) ? (1.0 - remainder) * first + remainder * next : first + remainder * gap;
    }
}

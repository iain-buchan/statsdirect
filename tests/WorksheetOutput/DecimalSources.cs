using SpreadsheetGear.Windows.Forms;
using StatsDirect.Data;
using StatsDirect.UI;
using StatsDirect.Utilities;
using System.Reflection;

internal static class DecimalSources
{
    internal static void Run(WorkbookView view, IGetCells reader, Action<bool, string> check)
    {
        var read = typeof(CellSelection).Assembly.GetType("StatsDirect.UI.CellArrayProcessor")!
            .GetMethod("ProcessCellArray", BindingFlags.Public | BindingFlags.Static)!;
        DoubleVariable Acquire(int column, int rows, DataAcquisitionMode mode)
        {
            var block = new CellSelection { LongestRowCount = rows };
            block.ColumnSelections.Add(new CellColumnSelection(reader)
            {
                ColumnIndex = column, RowIndex = 0, RowCount = rows, WorkbookPath = "decimal.xlsx", WorksheetName = "Sheet1"
            });
            var frame = (DataFrame)read.Invoke(null, [block, mode, 0, false, false, 1, "data"])!;
            return (DoubleVariable)frame.Variables[0];
        }
        const BindingFlags field = BindingFlags.NonPublic | BindingFlags.Instance;
        static Dictionary<int, T> Evidence<T>(DoubleVariable x, string name) =>
            (Dictionary<int, T>?)typeof(DoubleVariable).GetField(name, field)!.GetValue(x) ?? new();

        string[] readings =
        [
            "=2^-54", "=POWER(2,-34)", "=AB5/2", "=AC5/2", "=ROUND(AC2,9)",
            "=(AA3-AB3)", "=ABS(AB3-AA3)", "=IFERROR(N(AC15),99)", "=AC15/2",
            "=AA2/3", "=(AA2+AB2)/3", "=AA2*AB2", "=AA3+AB2", "=AVERAGE(AA3:AB3)",
            "=AVERAGE(6.6,9.00000000000001)", "=AVERAGE(AA2:AA1026)", "=IF(AA2>0,AC2,1)"
        ];
        view.GetLock();
        try
        {
            var cells = view.ActiveWorksheet.Cells;
            cells["A1:A30"].EntireRow.Hidden = false;
            cells["AA2"].Value = 6.6;
            cells["AB2"].Value = 6.8;
            cells["AA3"].Value = 9.00000000000001;
            cells["AB3"].Value = 9.0;
            cells["AA4"].Value = 52.3;
            cells["AB4"].Value = 52.1;
            cells["AB5"].Value = Math.ScaleB(1, -53);
            cells["AC1"].Value = "Measurements";
            cells["AC2"].Formula = "=AVERAGE($AA$2:$AB$2)";
            cells["AC3"].Formula = "=AVERAGE(6.6,6.8)";
            cells["A3"].EntireRow.Hidden = true;
            // AC4 deliberately blank. AC5 is the mean from AC2 pasted as a reading.
            cells["AC5"].Value = (6.6 + 6.8) / 2;
            cells["AC6"].Formula = "=IF(AA2=\"\",\"\",(AA2+AB2)/2)";
            cells["AC7"].Formula = "=IFERROR(N(AC2),99)";
            cells["AC8"].Formula = "=ABS((AB4-AA4))";
            cells["AC9"].Formula = "=SUM(AA2:AB2)/2";
            for (int i = 0; i < readings.Length; i++) cells[9 + i, 28].Formula = readings[i];
            cells["AD1"].Formula = "=AVERAGE(6.6,6.8)";
            cells["AD2"].Formula = "=(AA2+AB2)/2-(0.1+0.1)/2";
            cells["AD4"].Formula = "=(300000.2+300000.4-600000.6)";
            cells["AD5"].Value = Math.ScaleB(1, -33);
            cells["AD6"].Formula = "=(AA4-AB4)";
        }
        finally { view.ReleaseLock(); }

        var mixed = Acquire(28, 9 + readings.Length, DataAcquisitionMode.NumericPreserveRows);
        var targets = Evidence<double>(mixed, "DecimalCalculations");
        check(mixed.Data[0] == mixed.Data[2] && mixed.Data[0] != 6.7 && targets[0] == 6.7 &&
              !targets.ContainsKey(2), "A calculated mean and its literal copy retain independent origins");
        check(targets[3] == 6.7 && targets[4] == 6.7 && targets[5] == .2 && targets[6] == 6.7,
            "The decimal evidence follows IF, IFERROR, N, ABS, a local reference, and a sum divided by the number of readings");
        for (int i = 0; i < readings.Length; i++)
            check(!targets.ContainsKey(7 + i), $"No decimal recovery on {readings[i]}");
        var possible = Evidence<bool>(mixed, "PossibleCancellations");
        check(mixed.Data[12] > 0 && mixed.Data[13] > 0 && mixed.Data[14] > 0 && mixed.Data[15] > 0 &&
              Enumerable.Range(12, 4).All(i => !possible.ContainsKey(i)),
            "A real gap, its absolute value, copy and half keep their signs");
        foreach (var mode in new[] { DataAcquisitionMode.NumericPreserveRows, DataAcquisitionMode.NumericReplaceMissing })
        {
            var x = Acquire(29, 6, mode);
            var known = Evidence<double>(x, "DecimalCalculations");
            check(x.Data.Length == 5 && known[0] == 6.7 && known[2] == 0 && !known.ContainsKey(3) && known[4] == .2 &&
                  x.Data[2] == x.Data[3] && Evidence<bool>(x, "PossibleCancellations")[2],
                $"Decimal and cancellation evidence follows visible rows in {mode}");
        }
    }
}

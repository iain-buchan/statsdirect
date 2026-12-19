using ExcelDataReader;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace StatsDirect.UI;

// File > Open and Import worksheet must agree about records, quoting and delimiters.
internal static class DelimitedData
{
    internal sealed record Preview(char Separator, int Columns, string Text, int Consistent, int Numbers);
    internal delegate char SelectSeparator(Preview first, Preview other);

    internal static IExcelDataReader Open(Stream input, string extension, SelectSeparator choose, out char separator)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        separator = extension is ".tab" or ".tsv" ? '\t' : Detect(input, extension, choose);
        input.Position = 0;
        return Reader(input, separator);
    }

    private static IExcelDataReader Reader(Stream input, char separator) =>
        ExcelReaderFactory.CreateCsvReader(input, new ExcelReaderConfiguration
        {
            AutodetectSeparators = [separator], TrimWhiteSpace = false, LeaveOpen = true,
            FallbackEncoding = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage,
                EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
        });

    private static char Detect(Stream input, string extension, SelectSeparator choose)
    {
        byte[] sample = new byte[Math.Min(input.Length, 65536)];
        input.ReadExactly(sample);
        // End a bounded sample on a line, not part way through a UTF-8 sequence.
        int last = Array.LastIndexOf(sample, (byte)'\n');
        if (input.Length > sample.Length && last > 0) Array.Resize(ref sample, last + 1);
        // A semicolon inside a quoted comma field alone should not trigger a
        // prompt. Doubled quotes within a field toggle the state twice.
        bool quoted = false, commaSeen = false, semiSeen = false, tabSeen = false;
        foreach (byte b in sample)
        {
            if (b == '"') quoted = !quoted;
            if (quoted) continue;
            commaSeen |= b == ',';
            semiSeen |= b == ';';
            tabSeen |= b == '\t';
        }
        if (extension != ".csv" && tabSeen) return '\t';
        if (!semiSeen) return ',';
        if (!commaSeen) return ';';

        var comma = Inspect(sample, ',');
        var semi = Inspect(sample, ';');
        if (semi.Columns < 2) return ',';
        if (comma.Columns < 2) return ';';
        bool preferSemi = semi.Consistent != comma.Consistent ? semi.Consistent > comma.Consistent :
            semi.Numbers != comma.Numbers ? semi.Numbers > comma.Numbers :
            CultureInfo.CurrentCulture.TextInfo.ListSeparator == ";";
        var (preferred, alternative) = preferSemi ? (semi, comma) : (comma, semi);
        return choose?.Invoke(preferred, alternative) ?? preferred.Separator;
    }

    private static Preview Inspect(byte[] sample, char delimiter)
    {
        using var input = new MemoryStream(sample);
        using var reader = Reader(input, delimiter);
        int columns = reader.FieldCount, numbers = 0, consistent = 0;
        var preview = new List<string>();
        var format = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        if (delimiter == ';') format.NumberDecimalSeparator = ",";
        for (int row = 0; row < 12 && reader.Read(); row++)
        {
            if (columns > 0 && reader.GetString(columns - 1) != null) consistent++;
            var fields = new List<string>();
            for (int c = 0; c < Math.Min(8, columns); c++)
            {
                string text = reader.GetString(c) ?? "";
                if (double.TryParse(text, NumberStyles.Float, format, out double n) && double.IsFinite(n)) numbers++;
                if (row < 3) fields.Add(text.Length > 32 ? text[..32] + "…" : text);
            }
            if (row < 3) preview.Add(string.Join("  |  ", fields) + (columns > 8 ? "  …" : ""));
        }
        return new Preview(delimiter, columns, string.Join(Environment.NewLine, preview), consistent, numbers);
    }

    internal static char Choose(Preview first, Preview other)
    {
        using var dialog = new Form
        {
            Text = "Choose the column separator", StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, ShowIcon = false, MinimizeBox = false, MaximizeBox = false,
            AutoScaleMode = AutoScaleMode.Font, ClientSize = new Size(590, 333), MinimumSize = new Size(420, 365)
        };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(10), ColumnCount = 1, RowCount = 6 };
        for (int i = 0; i < 6; i++)
            layout.RowStyles.Add(i == 2 || i == 4 ? new RowStyle(SizeType.Percent, 50) : new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = "This file contains commas and semicolons. Which preview shows the right columns?", AutoSize = true, Dock = DockStyle.Fill });
        RadioButton Add(Preview option)
        {
            string label = option.Separator == ';' ? "Semicolon" : "Comma";
            var button = new RadioButton { Text = $"{label} ({option.Columns} columns)", AutoSize = true };
            layout.Controls.Add(button);
            layout.Controls.Add(new TextBox { Text = option.Text, AccessibleName = label + " preview", Multiline = true, ReadOnly = true,
                WordWrap = false, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill });
            return button;
        }
        var suggested = Add(first);
        Add(other);
        suggested.Checked = true;
        var ok = new Button { Text = "Use selection", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var actions = new FlowLayoutPanel { AutoSize = true, Anchor = AnchorStyles.Right };
        actions.Controls.AddRange([ok, cancel]);
        layout.Controls.Add(actions);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = ok;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(SdApplication.SoleInstance.DialogOwner) != DialogResult.OK) throw new OperationCanceledException();
        return suggested.Checked ? first.Separator : other.Separator;
    }
}

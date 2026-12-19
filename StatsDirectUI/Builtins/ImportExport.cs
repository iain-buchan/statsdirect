using System;
using System.IO;
using System.Windows.Forms;

using StatsDirect.Data;
using StatsDirect.Templates;
using StatsDirect.UI;
using StatsDirect.Utilities;

namespace StatsDirect.Builtins
{
    public static class ImportExport
    {
        public static StepOutput FileImportWorksheet(ITemplateHost host, ParameterBag parameters)
        {
            // import data to the active worksheet
            using OpenFileDialog openFileDialog = new();
            openFileDialog.ShowHelp = true;
            openFileDialog.Title = "Import worksheet data";
            openFileDialog.Filter = "Comma delimited (*.csv)|*.csv|Tab delimited (*.tab)|*.tab|Text file (*.txt)|*.txt|All files (*.*)|*.*";
            openFileDialog.CheckFileExists = true;

            DialogResult result = openFileDialog.ShowDialog(SdApplication.SoleInstance.DialogOwner);
            if (DialogResult.OK != result)
                return null;

            // If it's an Excel file, load it instead
            string suffix = Path.GetExtension(openFileDialog.FileName);
            if (".xls".Equals(suffix) || ".xlsx".Equals(suffix))
                throw new Exception("Please Open an excel file rather than Importing it.");

            using IProgressBar progress = host.StartProgress("Importing data", false);
            return FileImportAscii(openFileDialog.FileName);
        }


        public static StepOutput FileImportReport()
        {
            // import text to the active report
            using OpenFileDialog openFileDialog = new();
            openFileDialog.Title = "Import Text";
            openFileDialog.Filter = "ASCII Text (*.txt)|*.txt|All files (*.*)|*.*";
            openFileDialog.CheckFileExists = true;

            DialogResult result = openFileDialog.ShowDialog(SdApplication.SoleInstance.DialogOwner);
            if (DialogResult.OK != result)
            {
                return null;
            }
            using StreamReader sr = File.OpenText(openFileDialog.FileName);
            string fileContents = sr.ReadToEnd();
            ParameterBag outputParameters = new();
            outputParameters.AddOutput("rtf", fileContents);
            return new StepOutput(outputParameters);
        }

        private static StepOutput FileImportAscii(string path)
        {
            try
            {
                DataFrame frame = ReadWorksheet(path, DelimitedData.Choose);
                ParameterBag output = new();
                output.AddOutput("output", frame);
                return new StepOutput(output);
            }
            catch (OperationCanceledException) { throw new TemplateOperationCancelledException(); }
        }

        internal static DataFrame ReadWorksheet(string path, DelimitedData.SelectSeparator choose = null)
        {
            using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = DelimitedData.Open(input, Path.GetExtension(path).ToLowerInvariant(), choose, out _);
            int columns = reader.FieldCount, rows = reader.RowCount;
            if (columns > 16384 || rows > 1048576)
                throw new IOException("The table exceeds the worksheet limit of 1,048,576 rows or 16,384 columns.");
            if ((long)rows * columns * IntPtr.Size > GC.GetGCMemoryInfo().TotalAvailableMemoryBytes)
                throw new IOException("This table needs more memory than is available. Import a smaller table.");
            // The reader has already measured the file. Allocate once per column
            // instead of copying every earlier row on each StringVariable.SetData.
            DataFrame frame = new();
            var fields = new StringVariable[columns];
            for (int c = 0; c < columns; c++)
            {
                fields[c] = new StringVariable(rows, null);
                frame.Variables.Add(fields[c]);
            }
            int r = 0;
            while (reader.Read())
            {
                // RowCount can omit blank lines which Read still returns.
                if (r >= 1048576) throw new IOException("The table exceeds the worksheet row limit.");
                if (r == rows)
                {
                    rows = Math.Min(1048576, Math.Max(4, 2 * rows));
                    foreach (var field in fields) field.EnsureLength(rows);
                }
                for (int c = 0; c < columns; c++)
                    fields[c].Data[r] = reader.GetString(c) ?? string.Empty;
                r++;
            }
            if (r != rows)
                foreach (var field in fields) field.Data = field.Data[..r];
            return frame;
        }

        public static StepOutput FileExportWorksheet(ITemplateHost host, ParameterBag parameters)
        {
            using (SaveFileDialog saveFileDialog = new())
            {
                saveFileDialog.Title = "Export Data";
                saveFileDialog.Filter = "Comma delimited (*.csv)|*.csv|Tab delimited (*.tab)|*.tab";
                DataFrame data = parameters["data"].AsDataFrame;
                saveFileDialog.FileName = Path.GetFileNameWithoutExtension(data.Name) + ".csv";
                saveFileDialog.OverwritePrompt = true;
                if (saveFileDialog.ShowDialog(SdApplication.SoleInstance.DialogOwner) == DialogResult.OK)
                {
                    using IProgressBar progress = host.StartProgress("Exporting Worksheet", true);
                    WriteWorksheet(saveFileDialog.FileName, data, progress);
                }
            }
            return StepOutput.Empty();
        }

        internal static void WriteWorksheet(string destination, DataFrame data, IProgressBar progress)
        {
            char delimiter = Path.GetExtension(destination).ToLowerInvariant() is ".tab" or ".tsv" ? '\t' : ',';
            int rows = data.MaxRows;
            DocumentWrite.Save(destination, temp =>
            {
                using var output = new StreamWriter(temp);
                for (int r = -1; r < rows; r++)
                {
                    if (progress.Update((r + 1d) / (rows + 1d))) throw new TemplateOperationCancelledException();
                    for (int c = 0; c < data.VariableCount; c++)
                    {
                        if (c > 0) output.Write(delimiter);
                        var variable = (StringVariable)data.Variables[c];
                        string value = r < 0 ? variable.Title : r < variable.Length ? variable.Data[r] : null;
                        if (string.IsNullOrEmpty(value)) continue;
                        if (value.Contains(delimiter) || value.Contains('"') || value.Contains('\r') || value.Contains('\n') ||
                            value.Contains(';') || char.IsWhiteSpace(value[0]) || char.IsWhiteSpace(value[^1]))
                        {
                            output.Write('"');
                            output.Write(value.Replace("\"", "\"\""));
                            output.Write('"');
                        }
                        else output.Write(value);
                    }
                    output.WriteLine();
                }
                output.Flush();
                if (progress.Update(1)) throw new TemplateOperationCancelledException();
            });
        }
    }
}

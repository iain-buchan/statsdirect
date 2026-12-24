using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Linq;
using StatsDirect.UI;

// Convert Units, as the worksheet command and as the calculator offer it: the two have one list, each conversion says which unit its result
// is in, and each factor agrees with the definitions of its units.
internal static class UnitConversionChecks
{
    static int checks, failures;
    static void Check(bool ok, string message)
    {
        checks++; if (!ok) failures++;
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")}  unit conversion: {message}");
    }

    // In units of the International System, from their definitions: the international foot, pound, gallons and atmosphere, the litre of
    // 0.001 cubic metres, mercury at 0 degrees C (13595.1 kg per cubic metre), water at 4 degrees C (999.97) and standard gravity.
    const double Foot = 0.3048, Inch = Foot / 12, Pound = 0.45359237, Gravity = 9.80665, Atmosphere = 101325, Litre = 0.001;
    const double GallonUs = 231 * Inch * Inch * Inch, GallonBritish = 4.54609 * Litre, Btu = 1054.68, Horsepower = 550 * Foot * Pound * Gravity;
    const double PoundPerSquareInch = Pound * Gravity / (Inch * Inch), PoundPerSquareFoot = Pound * Gravity / (Foot * Foot);
    static readonly Dictionary<string, double> Units = new()
    {
        ["Atmospheres"] = Atmosphere, ["CM of Mercury (0°C)"] = 13595.1 * Gravity * 0.01, ["Inches of Mercury (32°F)"] = 13595.1 * Gravity * Inch,
        ["Feet of Water (39.2°F)"] = 999.97 * Gravity * Foot, ["Pounds/sq ft"] = PoundPerSquareFoot, ["Pounds/sq in"] = PoundPerSquareInch,
        ["Barrels, oil"] = 42 * GallonUs, ["Barrels (API)"] = 42 * GallonUs, ["Meter³"] = 1, ["Cubic Meters"] = 1,
        ["Gallon (US)"] = GallonUs, ["Gallons (US)"] = GallonUs, ["Gallons(US)"] = GallonUs, ["Gallons (British)"] = GallonBritish, ["Gallons(British)"] = GallonBritish,
        ["Quarts (US)"] = GallonUs / 4, ["Quarts (British)"] = GallonBritish / 4, ["Ounces (US)"] = GallonUs / 128, ["Ounces (British)"] = GallonBritish / 160,
        ["Ounces (Fluid-US)"] = GallonUs / 128, ["Ounces (Fluid-British)"] = GallonBritish / 160, ["Litres"] = Litre, ["Millilitres"] = Litre / 1000,
        ["Cubic centimetres"] = 1e-6, ["Cubic Centimetres"] = 1e-6, ["Cubic Cm"] = 1e-6, ["Cubic inches"] = Inch * Inch * Inch, ["Cubic Inches"] = Inch * Inch * Inch,
        ["Cubic Feet"] = Foot * Foot * Foot, ["Cubic Ft"] = Foot * Foot * Foot, ["Cubic Yards (US)"] = 27 * Foot * Foot * Foot,
        ["BTU (15.56°C)"] = Btu, ["Joule"] = 1, ["Calories (mean)"] = 4.19002, ["BTU/Minute"] = Btu / 60, ["Horsepower"] = Horsepower, ["Cheval-Vapeur"] = 75 * Gravity,
        ["Watts"] = 1, ["Kilowatts"] = 1000, ["Centimetres"] = 0.01, ["Millimetres"] = 0.001, ["Inches"] = Inch, ["Feet"] = Foot, ["Meters"] = 1, ["Yards"] = 3 * Foot,
        ["Kilometres"] = 1000, ["Miles"] = 5280 * Foot, ["Miles (nautical)"] = 1852, ["Rods"] = 16.5 * Foot, ["Feet/minute"] = Foot / 60,
        ["Meters/second"] = 1, ["Kilometres/hour"] = 1 / 3.6, ["Grams"] = 0.001, ["Kilograms"] = 1, ["Ounces"] = Pound / 16, ["Pounds"] = Pound,
        ["Tons (long)"] = 2240 * Pound, ["Tons (short)"] = 2000 * Pound, ["Tons (metric)"] = 1000,
    };

    internal static int Run()
    {
        checks = failures = 0;
        try
        {
            XNamespace schema = "http://www.statsdirect.com/schemas/Operation.xsd";
            var worksheet = XDocument.Load(Definition()).Descendants(schema + "option").Where(option => option.Attribute("value") != null)
                .Select(option => (Value: option.Attribute("value").Value, Label: option.Value)).ToArray();
            string[] calculator = null;
            var window = new Thread(() =>
            {
                using var control = new ctlConvertUnits();
                var list = (ComboBox)typeof(ctlConvertUnits).GetField("cboConversion", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(control);
                calculator = list.Items.Cast<object>().Select(item => item.GetType().GetProperty("Expression").GetValue(item) + "|" + item.GetType().GetProperty("ResultUnit").GetValue(item)
                    + "|" + list.GetItemText(item)).ToArray();
            });
            window.SetApartmentState(ApartmentState.STA);
            window.Start();
            window.Join();
            Check(worksheet.Length == 68 && calculator.SequenceEqual(worksheet.Select(c => c.Value + "|" + c.Label)), $"the worksheet command and the calculator offer the same {worksheet.Length} conversions");
            Check(worksheet.Select(c => c.Label).Distinct().Count() == worksheet.Length, "each is there once");
            Check(!calculator.Any(c => c.Contains('&') || c.Contains('#')), "and written with its degree and cubed signs");
            foreach ((string value, string label) in worksheet)
            {
                string[] parts = value.Split('|'), units = label.Split(" to ");
                if (units.Length != 2 || parts.Length != 2 || parts[1] != units[1]) { Check(false, label + " names its result " + parts[^1]); continue; }
                if (label == "Degrees (F) to Degrees (C)") { Check(parts[0] == "(X-32)/1.8", label); continue; }
                if (label == "Degrees (C) to Degrees (F)") { Check(parts[0] == "(X*1.8)+32", label); continue; }
                double factor = double.Parse(Regex.Match(parts[0], @"^X\*(\d+(\.\d+)?)$").Groups[1].Value, CultureInfo.InvariantCulture), exact = Units[units[0]] / Units[units[1]];
                // the list is written with three to seven figures
                Check(Math.Abs(factor / exact - 1) < 0.0015, $"{label}: {factor.ToString(CultureInfo.InvariantCulture)} where the definitions give {exact.ToString("G6", CultureInfo.InvariantCulture)}");
            }
        }
        catch (Exception error)
        {
            Check(false, "unexpected exception: " + error);
        }
        Console.WriteLine($"UNIT CONVERSION: {checks} checks, {failures} failures");
        return failures;
    }

    static string Definition()
    {
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var directory = new DirectoryInfo(start); directory != null; directory = directory.Parent)
            {
                string file = Path.Combine(directory.FullName, "StatsDirectUI", "Assets", "Operations", "ConvertUnits.xml");
                if (File.Exists(file)) return file;
            }
        throw new FileNotFoundException("Cannot locate the actual ConvertUnits operation definition.");
    }
}

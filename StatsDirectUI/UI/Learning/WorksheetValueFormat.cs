using SpreadsheetGear;
using System.Text.Json.Nodes;

namespace StatsDirect.UI.Learning;

// Assign a unit only if all numeric cells in the approved read agree. Never
// forward a format string or cell.Text, which may contain arbitrary literals.
internal sealed class WorksheetValueFormat
{
    private NumberFormatType? kind;

    internal void Observe(IRange cell, object value)
    {
        if (kind == NumberFormatType.General || value is not double number) return;
        var pattern = cell.NumberFormat;
        var section = WorksheetRImport.ActiveSection(pattern, number);
        var type = ReferenceEquals(section, pattern) ? cell.NumberFormatType : WorksheetRImport.SectionType(section);
        var unit = type switch
        {
            NumberFormatType.Percent => NumberFormatType.Percent,
            NumberFormatType.Date or NumberFormatType.DateTime when !WorksheetRImport.IsElapsed(section) => NumberFormatType.Date,
            _ => NumberFormatType.General
        };
        kind = kind == null || kind == unit ? unit : NumberFormatType.General;
    }

    internal void Apply(JsonObject column, bool date1904)
    {
        if (kind == NumberFormatType.Percent) column["unit"] = "percent";
        if (kind == NumberFormatType.Date) column["unit"] = date1904 ? "date1904" : "date1900";
    }

    // Use the workbook's date system and the same calendar conversion as worksheet
    // imports. The date system with origin in 1900 has a fictitious day at serial 60.
    internal static string DateText(double serial, bool date1904)
    {
        var date = WorksheetRImport.Classify(serial, static () => NumberFormatType.Date,
            static () => "yyyy-mm-dd", date1904, "");
        return date.Kind is WorksheetRImport.Kind.Date or WorksheetRImport.Kind.DateTime ? date.Text : null;
    }

    internal static JsonNode Project(JsonNode column)
    {
        var result = new JsonObject
        {
            ["index"] = column.I("index"), ["title"] = column.S("title"), ["values"] = column["values"].DeepClone()
        };
        string unit = column.S("unit");
        if (unit == "percent")
        {
            result["unit"] = "percent";
            result["valuesAreFractions"] = true;
        }
        else if (unit is "date1900" or "date1904")
        {
            result["unit"] = "dateSerial";
            result["dateSystem"] = unit == "date1904" ? "1904" : "1900";
            var dates = new JsonArray();
            foreach (var cell in column.A("values"))
            {
                if (cell is not JsonValue v || !TrySerial(v, out double serial))
                {
                    dates.Add(null);
                    continue;
                }
                string iso = DateText(serial, unit == "date1904");
                if (iso == null)
                {
                    result["hasInvalidDates"] = true;
                    return result;
                }
                dates.Add(iso);
            }
            result["isoDates"] = dates;
        }
        return result;
    }

    private static bool TrySerial(JsonValue value, out double serial)
    {
        if (value.TryGetValue<double>(out serial)) return true;
        if (!value.TryGetValue<int>(out int integer)) return false;
        serial = integer;
        return true;
    }
}

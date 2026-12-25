using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using StatsDirect.Numerics;

namespace StatsDirect.Utilities
{
    public class Parsing
    {
        /// <summary>The day that the worksheet gives a time without a date: 10:30 in a cell is 10:30 on this day.</summary>
        public static readonly DateTime NoDate = new(1899, 12, 30);

        private static readonly ConditionalWeakTable<CultureInfo, DateTimeFormatInfo> dateFormats = new();

        /// <summary>
        /// A date, a time or both, typed as text and read as the worksheet reads them: a time alone is on NoDate, and a year of two figures is one of
        /// 1930 to 2029. Read as .NET does, a time alone was that time today, and 30 to 49 were in the 2000s.
        /// </summary>
        /// <returns>DateTime.MinValue where the text is neither a date nor a time</returns>
        public static DateTime Cdate_Txt(string s)
        {
            DateTimeFormatInfo format = dateFormats.GetValue(CultureInfo.CurrentCulture, culture =>
            {
                var worksheet = (DateTimeFormatInfo)culture.DateTimeFormat.Clone();
                if (worksheet.Calendar is GregorianCalendar)
                {
                    var calendar = (Calendar)worksheet.Calendar.Clone();
                    calendar.TwoDigitYearMax = 2029;
                    worksheet.Calendar = calendar;
                }
                return worksheet;
            });
            if (!DateTime.TryParse(s, format, DateTimeStyles.NoCurrentDateDefault, out DateTime result))
                return DateTime.MinValue;
            return result.Date == DateTime.MinValue ? NoDate + result.TimeOfDay : result;
        }

        public static double Cdbl_Txt(string s)
        {
            if (!string.IsNullOrEmpty(s))
            {
                // Fix up e.g. 1.0D-3 to 1.0E-3
                s = s.Replace('D', 'E');
                s = s.Replace('d', 'e');
            }
            // The nearest double to the text as typed. Rounded to 14 decimal places, as it used to be, a P below 5e-15 became 0
            // and the fifteenth figure of anything typed to 15 was tidied away.
            return double.TryParse(s, out double result) ? result : Constant.MISSING;
        }

        public static int Cint_Txt(string s)
        {
            return int.TryParse(s, out int result) ? result : int.MinValue;
        }
    }
}

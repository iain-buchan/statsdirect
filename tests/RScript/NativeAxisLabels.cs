using System.Globalization;
using System.Xml.Linq;
using StatsDirect.Charting;
using StatsDirect.Numerics;
using StatsDirect.Templates;

internal static partial class Program
{
    private static void CheckNativeAxisLabels()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            foreach (string name in new[] { "en-GB", "de-DE" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
                foreach ((double low, double high) in new[]
                {
                    (201.0, 402.0), (0.0, 2.0), (-3.2, 2.1),
                    (0.000125, 0.00055), (1e-20, 6e-20), (225.5, 228.0),
                    (0.00002, 0.0001), (0.0000002, 0.000001)
                })
                foreach (bool vertical in new[] { false, true })
                {
                    var scale = (ILinearAxisScale)AxisScalerFactory.AxisScalerFor(ScaleType.Linear)
                        .QAxis(low, low > 0 ? low : 0.1, high, vertical, false);
                    var ticks = scale.Tics();
                    string separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
                    Check(ticks.Count > 1 && ticks.All(t =>
                        !System.Text.RegularExpressions.Regex.IsMatch(t.Label,
                            System.Text.RegularExpressions.Regex.Escape(separator) + "0+$") &&
                        double.TryParse(t.Label, NumberStyles.Float, CultureInfo.CurrentCulture, out double parsed) &&
                        Math.Abs(parsed - t.Value) <= 2e-15 * Math.Max(Math.Abs(t.Value), 1e-300))
                        // one notation for the whole axis, plain decimals unless a tick needs more than six (0.00002 stays plain, 0.0000002 goes scientific)
                        && ticks.Where(t => t.Value != 0).Select(t => t.Label.Contains('E')).Distinct().Count() <= 1
                        && (low != 0.00002 || ticks.All(t => !t.Label.Contains('E'))) && (low != 0.0000002 || ticks.Where(t => t.Value != 0).All(t => t.Label.Contains('E'))),
                        $"automatic {(vertical ? "vertical" : "horizontal")} axis {low:R}..{high:R} in {name} keeps its values without redundant decimal zeros, in one notation");
                }
            }

            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-GB");
            BoxWhiskerOptions options = new()
            {
                Orientation = ChartOrientation.Horizontal, Title = "PEFR measurements",
                XAxisTitle = "PEFR", SeriesTitles = new[] { "PEFR Before", "PEFR After" },
                Cco = 0.95, UseInnerFence = true, UseOuterFence = true, AxisLineThickness = 1
            };
            ChartDefinition definition = new() { ChartType = ChartType.BoxWhisker, ChartOptions = options };
            definition.AddYSeries(new DoubleSeries(new double[] { 312, 242, 340, 388, 296, 254, 391, 402, 290 }, "PEFR Before"));
            definition.AddYSeries(new DoubleSeries(new double[] { 300, 201, 232, 312, 220, 256, 328, 330, 231 }, "PEFR After"));
            definition.ScaleParameters.X.ScaleType = ScaleType.Linear;
            definition.ScaleParameters.X.AxisScale = AxisScalerFactory.AxisScalerFor(ScaleType.Linear)
                .QAxis(201, 201, 402, false, false);
            Type type = typeof(ChartDefinition).Assembly.GetType("StatsDirect.Charting.SvgCanvasFactory", true);
            using IChartRenderer renderer = ChartRendererFactory.ChartRendererFor(definition,
                (ICanvasFactory)Activator.CreateInstance(type, true));
            renderer.Plot(null, false);
            using Stream image = renderer.Canvas.DetachAndReturnImageStream();
            XElement svg = XElement.Load(image);
            string[] text = svg.Descendants().Where(e => e.Name.LocalName == "text").Select(e => e.Value).ToArray();
            Check(text.Contains("200") && text.Contains("400") && !text.Contains("200.0") && !text.Contains("400.0"),
                "the rendered example-workbook PEFR box plot labels whole ticks as 200 through 400");

            // The title of the vertical axis stands clear of the numbers beside it. Its letters stood 3 units from the widest number up to 5.4.30,
            // and the tails of letters such as p, about 4 units long, reached the numbers.
            foreach (double scaleOfValues in new[] { 1.0, 1000.0, 0.001 })
            {
                FunnelOptions plot = new(FunnelKind.Ratio, scaleOfValues, 0, new double[] { 20, 30, 45 }, new[] { 0.9 * scaleOfValues, scaleOfValues, 1.2 * scaleOfValues }, new[] { "A", "B", "C" }, null)
                    { Scale = scaleOfValues, Title = "Funnel plot", XAxisTitle = "Expected events", YAxisTitle = "Age-adjusted rate by group" };
                XElement picture = RenderNativeChartD(ChartRendererFactory.PrepForLater(ChartType.Funnel, plot)).svg;
                using System.Drawing.Bitmap page = new(1, 1);
                using System.Drawing.Graphics graphics = System.Drawing.Graphics.FromImage(page);
                using System.Drawing.Font font = new("Arial", 20, System.Drawing.GraphicsUnit.Pixel);   // the size that the drawing states for both
                (double X, string Text)[] placed = picture.Descendants().Where(e => e.Name.LocalName == "g").Select(g => (double.Parse(g.Attribute("transform")!.Value.Split('(', ',')[1], CultureInfo.InvariantCulture), g.Value.Trim())).ToArray();
                double axis = picture.Descendants().Where(e => e.Name.LocalName == "line" && e.Attribute("x1")!.Value == e.Attribute("x2")!.Value).Select(e => double.Parse(e.Attribute("x1")!.Value, CultureInfo.InvariantCulture)).First();
                double numbers = placed.Where(p => p.X < axis && double.TryParse(p.Text, out _)).Min(p => p.X - graphics.MeasureString(p.Text, font, System.Drawing.PointF.Empty, System.Drawing.StringFormat.GenericTypographic).Width);
                double tails = font.FontFamily.GetCellDescent(System.Drawing.FontStyle.Regular) * font.Size / font.FontFamily.GetEmHeight(System.Drawing.FontStyle.Regular);
                double title = placed.Single(p => p.Text == plot.YAxisTitle).X, clear = numbers - title - tails;
                Console.WriteLine($"      the axis title ends at {title + tails:F1}, tails included; the numbers begin at {numbers:F1}: {clear:F1} between them");
                Check(picture.ToString().Contains("font-size:20px", StringComparison.Ordinal) && clear >= 6 && clear <= 16 && title > 40, "the vertical axis title stands clear of the numbers of the axis, tails included, and near them");
            }
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}

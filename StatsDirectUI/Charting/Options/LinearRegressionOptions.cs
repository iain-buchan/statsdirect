using System;

namespace StatsDirect.Charting
{
    [Serializable]
    public class LinearRegressionOptions : ChartOptions
    {
        internal Builtins.SimpleLinearRegressionContext.LocalFit LocalLine { get; init; }
        internal double Value(double x) => LocalLine?.Value(x) ?? Slope * x + Intercept;

        public double Slope { get; set; }
        public double Intercept { get; set; }
        public bool FullWidth { get; set; }

        public override bool ShowLegendIsRelevant => false;

        public override void Accept(IChartOptionVisitor visitor)
        {
            visitor.Visit(this);
        }
    }
}

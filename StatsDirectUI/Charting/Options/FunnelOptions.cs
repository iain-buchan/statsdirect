using System;
using StatsDirect.Numerics;

namespace StatsDirect.Charting
{
    /// <summary>
    /// A funnel plot of units about a target: each unit's place, and what its control limits are worked out from
    /// (the kind of plot, the target and the variance between units where over-dispersion is allowed for).
    /// </summary>
    [Serializable]
    public class FunnelOptions : GenericOptions
    {
        public FunnelKind Kind;
        public double Target;

        /// <summary>The additive variance between units; 0 for exact limits.</summary>
        public double Tau2;

        /// <summary>The proportion of cases with the event, where the events of a ratio are the outcomes of cases; 0 where they are Poisson counts.</summary>
        public double Proportion;

        /// <summary>What the ratios are multiplied by: 1, or the overall rate where the plot is of risk-adjusted rates. The target is given multiplied.</summary>
        public double Scale = 1.0;

        /// <summary>Each unit's precision: its number of cases, or its expected events.</summary>
        public double[] X;

        /// <summary>Each unit's value: its proportion, or its ratio of observed to expected events times the scale.</summary>
        public double[] Y;
        public string[] Labels;

        /// <summary>Where each unit lies about the limits, as FunnelLimits.Flag gives it; units beyond the outer limits are labelled.</summary>
        public int[] Flags;

        /// <summary>The limits at one place along the plot, on the scale of its values.</summary>
        public void Limits(double along, double tail, out double lower, out double upper)
        {
            FunnelLimits.Limits(Kind, Target / Scale, along, tail, Tau2, out lower, out upper, Proportion);
            lower *= Scale;
            upper *= Scale;
        }

        /// <summary>Where a unit lies about the limits, once its own count is looked at: see FunnelLimits.Place.</summary>
        public int Place(double along, double up, int byLines) => FunnelLimits.Place(Kind, Target / Scale, along, up / Scale, byLines, Proportion);

        public override bool ShowLegendIsRelevant => false;

        public override void Accept(IChartOptionVisitor visitor)
        {
            visitor.Visit(this);
        }

        public FunnelOptions(FunnelKind kind, double target, double tau2, double[] x, double[] y, string[] labels, int[] flags)
        {
            Kind = kind;
            Target = target;
            Tau2 = tau2;
            X = x;
            Y = y;
            Labels = labels;
            Flags = flags;
        }
    }
}

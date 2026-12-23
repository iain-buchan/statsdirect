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

        /// <summary>Each unit's precision: its number of cases, or its expected events.</summary>
        public double[] X;

        /// <summary>Each unit's value: its risk-adjusted proportion, or its ratio of observed to expected events.</summary>
        public double[] Y;
        public string[] Labels;

        /// <summary>Where each unit lies about the limits, as FunnelLimits.Flag gives it; units beyond the outer limits are labelled.</summary>
        public int[] Flags;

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

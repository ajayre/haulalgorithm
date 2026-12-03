using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// A published haul is one load, haul, dump, and return.
    /// Cut volume equals dumped volume divided by shrink, within half a percent.
    /// </summary>
    public sealed class CycleCheckTests
    {
        /// <summary>Cubic yards per metre of depth in these tests. One metre of depth is one cubic yard.</summary>
        private const Double AREA = 1.0;

        /// <summary>Bank cut required per bank fill. Shrink is the reciprocal.</summary>
        private const Double RATIO = 1.2;

        /// <summary>
        /// A haul whose cut is the dumped volume divided by shrink passes.
        /// Several cut pieces before the dump are still one load.
        /// </summary>
        [Fact]
        public void Check_BalancedHaul_Passes()
        {
            // Shrink is 1/1.2. Dumped 1.0 requires cut 1.2.
            Pass Haul = MakePass(1.2, 1.0);
            LifecyclePlanner.Result Lifecycle = LifecycleOf(
                Phase(LifecyclePlanner.Phase.LineupCut),
                Phase(LifecyclePlanner.Phase.Cut),
                Phase(LifecyclePlanner.Phase.LineupCut),
                Phase(LifecyclePlanner.Phase.Cut),
                Phase(LifecyclePlanner.Phase.Transit),
                Phase(LifecyclePlanner.Phase.LineupFill),
                Phase(LifecyclePlanner.Phase.Fill));
            List<CycleViolation> Violations = CycleCheck.Check(
                new List<Pass> { Haul },
                Lifecycle,
                AREA,
                RATIO);
            Assert.Empty(Violations);
        }

        /// <summary>
        /// A gap under half a percent is still one cycle.
        /// </summary>
        [Fact]
        public void Check_WithinHalfAPercent_Passes()
        {
            Pass Haul = MakePass(1.2 * 1.004, 1.0);
            List<CycleViolation> Violations = CycleCheck.Check(
                new List<Pass> { Haul },
                null,
                AREA,
                RATIO);
            Assert.Empty(Violations);
        }

        /// <summary>
        /// A gap over half a percent is reported.
        /// </summary>
        [Fact]
        public void Check_VolumeOffByTwoPercent_Fails()
        {
            Pass Haul = MakePass(1.2 * 1.02, 1.0);
            List<CycleViolation> Violations = CycleCheck.Check(
                new List<Pass> { Haul },
                null,
                AREA,
                RATIO);
            Assert.Contains(Violations, Item => Item.Warning.Contains("shrink"));
        }

        /// <summary>
        /// A haul that cuts and never dumps is the last-haul bug.
        /// </summary>
        [Fact]
        public void Check_CutWithoutDump_Fails()
        {
            Pass Haul = MakePass(1.2, 0.0);
            List<CycleViolation> Violations = CycleCheck.Check(
                new List<Pass> { Haul },
                null,
                AREA,
                RATIO);
            Assert.Contains(Violations, Item => Item.Warning.Contains("does not dump"));
        }

        /// <summary>
        /// A cut driven after the dump is a second cycle on the same haul.
        /// </summary>
        [Fact]
        public void Check_CutAfterDump_Fails()
        {
            Pass Haul = MakePass(1.2, 1.0);
            LifecyclePlanner.Result Lifecycle = LifecycleOf(
                Phase(LifecyclePlanner.Phase.Cut),
                Phase(LifecyclePlanner.Phase.Fill),
                Phase(LifecyclePlanner.Phase.Cut));
            List<CycleViolation> Violations = CycleCheck.Check(
                new List<Pass> { Haul },
                Lifecycle,
                AREA,
                RATIO);
            Assert.Contains(Violations, Item => Item.Warning.Contains("second load"));
        }

        /// <summary>Builds a one-cell haul.</summary>
        /// <param name="CutDepthM">Cut depth in metres. Zero is no load.</param>
        /// <param name="FillDepthM">Fill depth in metres. Zero is no dump.</param>
        /// <returns>The haul.</returns>
        private static Pass MakePass
            (
            Double CutDepthM,
            Double FillDepthM
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cuts =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fills =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            if (CutDepthM > 0.0)
            {
                Cuts.Add(((0, 0), CutDepthM));
            }

            if (FillDepthM > 0.0)
            {
                Fills.Add(((1, 0), FillDepthM));
            }

            return new Pass(Cuts, Fills, 1.0, 10.0, (0.0, 0.0), (1.0, 0.0), (2.0, 0.0), (3.0, 0.0));
        }

        /// <summary>Builds a one-haul lifecycle from the given phases.</summary>
        /// <param name="Segments">Segments already tagged with route 1.</param>
        /// <returns>The lifecycle.</returns>
        private static LifecyclePlanner.Result LifecycleOf
            (
            params LifecyclePlanner.Segment[] Segments
            )
        {
            return new LifecyclePlanner.Result(
                true,
                new List<LifecyclePlanner.Segment>(Segments),
                0,
                1.0,
                String.Empty);
        }

        /// <summary>Builds a two-point segment on haul 1.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Phase
            (
            LifecyclePlanner.Phase Phase
            )
        {
            LifecyclePlanner.Segment Built = new LifecyclePlanner.Segment(
                Phase,
                false,
                new List<(Double X, Double Y)> { (0.0, 0.0), (1.0, 0.0) });
            Built.RouteNumber = 1;
            return Built;
        }
    }
}

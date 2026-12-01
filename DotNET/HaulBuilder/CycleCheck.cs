using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Checks that every published haul is one load, haul, dump, and return.
    /// Several cut pieces before the dump are one load. A cut after the dump is a second cycle.
    /// Cut volume must equal dumped volume divided by shrink, within half a percent.
    /// Shrink is the reciprocal of the cut/fill ratio: bank cut per bank fill.
    /// Tests throw. A reference run records the violations and returns the plan.
    /// </summary>
    internal static class CycleCheck
    {
        /// <summary>
        /// Relative gap allowed between cut volume and dumped volume divided by shrink.
        /// </summary>
        public const Double RELATIVE_TOLERANCE = 0.005;

        /// <summary>
        /// Volumes at or under this are an empty side of the haul.
        /// Smaller than a millimetre on one cell.
        /// </summary>
        private const Double EMPTY_BCY = 0.0001;

        /// <summary>
        /// When true, a violating haul throws. Tests set this. A reference run leaves it clear.
        /// </summary>
        public static Boolean ThrowOnViolation { get; set; }

        /// <summary>
        /// Checks every published haul. The lifecycle supplies the drive order.
        /// The cell lists supply the volumes.
        /// </summary>
        /// <param name="Passes">Published hauls in drive order. Null is no hauls.</param>
        /// <param name="Lifecycle">Guided segments. Null skips the second-cycle check.</param>
        /// <param name="AreaBcyPerMetre">
        /// Cubic yards per metre of depth, applied the same way to cut and dump.
        /// Shrink then turns the dumped volume into the cut volume it came from.
        /// </param>
        /// <param name="CutFillRatio">Bank cut required per bank fill. Shrink is one over this.</param>
        /// <param name="GuidedRouteNumber">
        /// Guidance route number for each published haul, from before bowl close and before road trips were inserted.
        /// Null uses the published index. A haul that is not in the map has no second-cycle segments.
        /// </param>
        /// <returns>Violations. Empty when every haul is one balanced cycle.</returns>
        internal static List<CycleViolation> Check
            (
            IReadOnlyList<Pass>? Passes,
            LifecyclePlanner.Result? Lifecycle,
            Double AreaBcyPerMetre,
            Double CutFillRatio,
            Dictionary<Pass, Int32>? GuidedRouteNumber = null
            )
        {
            List<CycleViolation> Violations = new List<CycleViolation>();
            if ((Passes == null) || (Passes.Count == 0))
            {
                return Violations;
            }

            // Bank fill is the geometric dump times the ratio, so cut = dumped / shrink.
            Double Shrink = (CutFillRatio > 0.0) && Double.IsFinite(CutFillRatio)
                ? 1.0 / CutFillRatio
                : 1.0;
            Dictionary<Int32, List<LifecyclePlanner.Segment>> ByRoute = GroupRoutes(Lifecycle);
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass? Haul = Passes[Index];
                if (Haul == null)
                {
                    continue;
                }

                Int32 Number = Index + 1;
                Double Cut = Volume(Haul.CutCells, AreaBcyPerMetre);
                Double Dumped = Volume(Haul.FillCells, AreaBcyPerMetre);
                Boolean HasCut = Cut > EMPTY_BCY;
                Boolean HasDump = Dumped > EMPTY_BCY;
                if (HasCut && !HasDump)
                {
                    Violations.Add(new CycleViolation(
                        Number,
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "Haul {0} cuts {1:F3} BCY and does not dump.",
                            Number,
                            Cut)));
                }
                else if (HasDump && !HasCut)
                {
                    Violations.Add(new CycleViolation(
                        Number,
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "Haul {0} dumps {1:F3} BCY and does not load.",
                            Number,
                            Dumped)));
                }
                else if (HasCut && HasDump)
                {
                    Double ExpectedCut = Dumped / Shrink;
                    Double Scale = Math.Max(Cut, ExpectedCut);
                    if (Math.Abs(Cut - ExpectedCut) > (RELATIVE_TOLERANCE * Scale))
                    {
                        Violations.Add(new CycleViolation(
                            Number,
                            String.Format(
                                CultureInfo.InvariantCulture,
                                "Haul {0} cut {1:F3} BCY is not dumped {2:F3} BCY / shrink {3:F4} (expected cut {4:F3} BCY).",
                                Number,
                                Cut,
                                Dumped,
                                Shrink,
                                ExpectedCut)));
                    }
                }

                Int32 Guided = Number;
                if (GuidedRouteNumber != null)
                {
                    // Road trips inserted after guidance are not in the map. Their volume is still checked.
                    if (!GuidedRouteNumber.TryGetValue(Haul, out Guided))
                    {
                        Guided = 0;
                    }
                }

                if ((Guided > 0)
                    && ByRoute.TryGetValue(Guided, out List<LifecyclePlanner.Segment>? Segments)
                    && DrivesASecondCycle(Segments))
                {
                    Violations.Add(new CycleViolation(
                        Number,
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "Haul {0} drives a second load after it has already dumped.",
                            Number)));
                }
            }

            return Violations;
        }

        /// <summary>Groups guided segments by their haul number, in drive order.</summary>
        /// <param name="Lifecycle">Guided lifecycle. Null is an empty map.</param>
        /// <returns>Segments for each positive route number.</returns>
        private static Dictionary<Int32, List<LifecyclePlanner.Segment>> GroupRoutes
            (
            LifecyclePlanner.Result? Lifecycle
            )
        {
            Dictionary<Int32, List<LifecyclePlanner.Segment>> ByRoute =
                new Dictionary<Int32, List<LifecyclePlanner.Segment>>();
            if ((Lifecycle == null) || (Lifecycle.Segments == null))
            {
                return ByRoute;
            }

            foreach (LifecyclePlanner.Segment Segment in Lifecycle.Segments)
            {
                if (Segment.RouteNumber <= 0)
                {
                    continue;
                }

                if (!ByRoute.TryGetValue(Segment.RouteNumber, out List<LifecyclePlanner.Segment>? Segments))
                {
                    Segments = new List<LifecyclePlanner.Segment>();
                    ByRoute[Segment.RouteNumber] = Segments;
                }

                Segments.Add(Segment);
            }

            return ByRoute;
        }

        /// <summary>
        /// True when a cut is driven after a fill on the same haul.
        /// Several cuts before the first fill are still one load.
        /// </summary>
        /// <param name="Segments">One haul's segments in drive order.</param>
        /// <returns>True when the haul contains a second cycle.</returns>
        private static Boolean DrivesASecondCycle
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            Boolean SeenDump = false;
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if ((Segment.Phase == LifecyclePlanner.Phase.Fill)
                    || (Segment.Phase == LifecyclePlanner.Phase.LineupFill))
                {
                    SeenDump = true;
                }

                if (SeenDump
                    && ((Segment.Phase == LifecyclePlanner.Phase.Cut)
                        || (Segment.Phase == LifecyclePlanner.Phase.LineupCut)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Sums geometric volume of a cell list.</summary>
        /// <param name="Cells">Cells and depths. Null is zero.</param>
        /// <param name="AreaBcyPerMetre">Bank cubic yards per metre of depth.</param>
        /// <returns>Volume in bank cubic yards.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells,
            Double AreaBcyPerMetre
            )
        {
            if ((Cells == null) || !(AreaBcyPerMetre > 0.0))
            {
                return 0.0;
            }

            Double Sum = 0.0;
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                Double Depth = Cells[Index].DepthM;
                if (Double.IsFinite(Depth) && (Depth > 0.0))
                {
                    Sum += Depth * AreaBcyPerMetre;
                }
            }

            return Sum;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Checks that each published haul is one scraper cycle and that the booked
    /// load is the soil that cycle cuts. Debug builds throw. Tests turn the same
    /// throw on. A release plan keeps the list so the caller can print it.
    /// </summary>
    internal static class HaulCycleCheck
    {
        /// <summary>
        /// Relative tolerance on a load. Half a percent of the bowl.
        /// </summary>
        private const Double TOLERANCE_FRACTION = 0.005;

        /// <summary>
        /// True when a violation throws. Debug builds start with this on.
        /// </summary>
        internal static Boolean ThrowOnViolation { get; set; }

        /// <summary>
        /// Sets the throw for a debug build. A release build leaves it off.
        /// </summary>
        static HaulCycleCheck()
        {
#if DEBUG
            ThrowOnViolation = true;
#endif
        }

        /// <summary>
        /// Throws when <see cref="ThrowOnViolation"/> is set and a haul breaks a cycle rule.
        /// </summary>
        /// <param name="Result">Completed plan.</param>
        /// <param name="Grid">Field grid the volumes are measured on.</param>
        internal static void Verify
            (
            HaulBuilderResult Result,
            Grid Grid
            )
        {
            List<String> Failures = FindViolations(Result, Grid);
            if ((Failures.Count == 0) || !ThrowOnViolation)
            {
                return;
            }

            throw new InvalidOperationException(String.Join("; ", Failures));
        }

        /// <summary>
        /// Lists every broken cycle rule. Empty when the published hauls agree with the grid.
        /// </summary>
        /// <param name="Result">Completed plan.</param>
        /// <param name="Grid">Field grid the volumes are measured on.</param>
        /// <returns>One line per violation, each naming the haul.</returns>
        internal static List<String> FindViolations
            (
            HaulBuilderResult Result,
            Grid Grid
            )
        {
            List<String> Failures = new List<String>();
            if ((Result == null) || (Result.Route == null) || (Result.Route.OrderedPasses == null) || (Grid == null))
            {
                return Failures;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillScale = Grid.Compaction > 0.0 ? Grid.Compaction : 1.0;
            Double FillPer = CutPer * FillScale;
            Double Bowl = 0.0;
            if ((Result.Options != null) && (Result.Options.SwellFactor > 0.0))
            {
                Bowl = Result.Options.ScraperCapacityLcy / Result.Options.SwellFactor;
            }

            Double Band = Bowl > 0.0 ? TOLERANCE_FRACTION * Bowl : 0.05;
            List<Pass> Passes = Result.Route.OrderedPasses;
            Double Booked = 0.0;
            Double CutSum = 0.0;
            Dictionary<Int32, List<LifecyclePlanner.Segment>> ByRoute =
                new Dictionary<Int32, List<LifecyclePlanner.Segment>>();
            if ((Result.LifecycleGuidance != null) && (Result.LifecycleGuidance.Segments != null))
            {
                foreach (LifecyclePlanner.Segment Segment in Result.LifecycleGuidance.Segments)
                {
                    if (!ByRoute.TryGetValue(Segment.RouteNumber, out List<LifecyclePlanner.Segment> Group))
                    {
                        Group = new List<LifecyclePlanner.Segment>();
                        ByRoute[Segment.RouteNumber] = Group;
                    }

                    Group.Add(Segment);
                }
            }

            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Int32 Number = Index + 1;
                Pass Pass = Passes[Index];
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                Double CutBcy = Volume(Pass.CutCells, CutPer);
                Double SpreadBcy = Volume(Pass.FillCells, FillPer);
                Booked += Pass.LoadBcy;
                CutSum += CutBcy;
                // The booked load is the cut taken off the grid, not a second copy of the path.
                if (Math.Abs(CutBcy - Pass.LoadBcy) > Band)
                {
                    Failures.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Haul {0}: cut volume {1:F3} BCY is not the booked load {2:F3} BCY.",
                        Number,
                        CutBcy,
                        Pass.LoadBcy));
                }

                // Fill cells that were never driven are not a dump. A cut with no
                // Fill segment is named even when the cut is inside the band.
                Boolean DrewPath = ByRoute.TryGetValue(Number, out List<LifecyclePlanner.Segment> Owned);
                Boolean DrewDump = DrewPath && HasFill(Owned);
                if (DrewPath && !DrewDump)
                {
                    SpreadBcy = 0.0;
                    if (CutBcy > 0.0)
                    {
                        Failures.Add(String.Format(
                            CultureInfo.InvariantCulture,
                            "Haul {0}: cut {1:F3} BCY has no dump.",
                            Number,
                            CutBcy));
                    }
                }
                else if (Math.Abs(SpreadBcy - CutBcy) > Band)
                {
                    Failures.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Haul {0}: dumped volume {1:F3} BCY is not the cut {2:F3} BCY.",
                        Number,
                        SpreadBcy,
                        CutBcy));
                }

                if (DrewPath && (LoadTransitions(Owned) > 1))
                {
                    Failures.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Haul {0}: the bowl is loaded {1} times. One haul is one cycle.",
                        Number,
                        LoadTransitions(Owned)));
                }
            }

            // The cells are the soil taken off the grid. Their volume is the moved volume.
            if (Math.Abs(CutSum - Booked) > Math.Max(Band, TOLERANCE_FRACTION * Math.Max(Booked, 1.0)))
            {
                Failures.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Booked loads {0:F3} BCY do not match the cut taken off the grid {1:F3} BCY.",
                    Booked,
                    CutSum));
            }

            return Failures;
        }

        /// <summary>
        /// True when the drawn path has a fill segment. Fill cells alone are not a dump.
        /// </summary>
        /// <param name="Segments">Segments of one haul, in drive order.</param>
        /// <returns>True when a dump was drawn.</returns>
        private static Boolean HasFill
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            if (Segments == null)
            {
                return false;
            }

            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (Segment.Phase == LifecyclePlanner.Phase.Fill)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// How many times a haul goes from empty to loaded. Cuts before the first dump count once.
        /// </summary>
        /// <param name="Segments">Segments of one haul, in drive order.</param>
        /// <returns>The number of empty-to-loaded transitions.</returns>
        private static Int32 LoadTransitions
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            Int32 Transitions = 0;
            Boolean Loading = false;
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (Segment.Phase == LifecyclePlanner.Phase.Cut)
                {
                    if (!Loading)
                    {
                        Transitions += 1;
                        Loading = true;
                    }
                }
                else if (Segment.Phase == LifecyclePlanner.Phase.Fill)
                {
                    Loading = false;
                }
            }

            return Transitions;
        }

        /// <summary>
        /// Bank volume of a cell list.
        /// </summary>
        /// <param name="Cells">Cells and depths.</param>
        /// <param name="PerMetre">Bank cubic yards per metre of depth.</param>
        /// <returns>Bank cubic yards.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double PerMetre
            )
        {
            Double Sum = 0.0;
            if (Cells == null)
            {
                return Sum;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Sum += Entry.DepthM * PerMetre;
            }

            return Sum;
        }
    }
}

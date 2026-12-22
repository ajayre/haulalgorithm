using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Pulls routes guidance could not build out of the plan so their soil can be
    /// packed again. An empty route is not put back.
    /// </summary>
    internal static class FailedRouteRepacker
    {
        /// <summary>Routes that still have a path, and the cells taken off the ones that do not.</summary>
        internal sealed class Taken
        {
            /// <summary>Pass plans that guidance built, in the same order as <see cref="Passes"/>.</summary>
            public List<LifecyclePlanner.PassPlan> Plans =
                new List<LifecyclePlanner.PassPlan>();

            /// <summary>Route passes that guidance built.</summary>
            public List<Pass> Passes = new List<Pass>();

            /// <summary>Cut depth taken off routes that were not built.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();

            /// <summary>Fill depth taken off routes that were not built.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();

            /// <summary>Reason for each cut cell, from the route that failed.</summary>
            public Dictionary<(Int32 Bx, Int32 By), String> CutReason =
                new Dictionary<(Int32 Bx, Int32 By), String>();

            /// <summary>Reason for each fill cell, from the route that failed.</summary>
            public Dictionary<(Int32 Bx, Int32 By), String> FillReason =
                new Dictionary<(Int32 Bx, Int32 By), String>();

            /// <summary>How many routes were removed.</summary>
            public Int32 FailedCount;
        }

        /// <summary>
        /// True when this pass has no cut run and no fill run to drive.
        /// </summary>
        /// <param name="Plan">Sequenced pass.</param>
        /// <returns>True when the route must not stay in the plan.</returns>
        internal static Boolean WasNotBuilt
            (
            LifecyclePlanner.PassPlan Plan
            )
        {
            if (Plan == null)
            {
                return true;
            }

            if (Plan.DeferredEntirePass)
            {
                return true;
            }

            // A pass the sequencer left with nothing to drive is the same hole.
            return (Plan.Cut.Runs.Count == 0) && (Plan.Fill.Runs.Count == 0);
        }

        /// <summary>
        /// True when only one side of a haul can be driven, or neither.
        /// A fill with no cut spreads soil the bowl never picked up. A cut with no fill never empties the bowl.
        /// </summary>
        /// <param name="Plan">Sequenced pass.</param>
        /// <param name="Pass">The haul the plan was built from. It says which sides were meant to be worked.</param>
        /// <returns>True when the haul must not be published.</returns>
        internal static Boolean CannotCarryALoad
            (
            LifecyclePlanner.PassPlan Plan,
            Pass Pass
            )
        {
            if (WasNotBuilt(Plan))
            {
                return true;
            }

            // The land plane works one side at a time. It carries no load.
            if (Pass.Finishing)
            {
                return false;
            }

            return ((Plan.Cut.Runs.Count == 0) && HasDepth(Pass.CutCells))
                || ((Plan.Fill.Runs.Count == 0) && HasDepth(Pass.FillCells));
        }

        /// <summary>
        /// Tells whether a side of a haul has soil to move.
        /// </summary>
        /// <param name="Cells">Cut or fill cells.</param>
        /// <returns>True when a cell has depth.</returns>
        private static Boolean HasDepth
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            if (Cells == null)
            {
                return false;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM > 0.0)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Splits a sequenced plan into routes that have a path and cells that do not.
        /// </summary>
        /// <param name="Route">Route whose passes line up with <paramref name="Plans"/>.</param>
        /// <param name="Plans">Pass plans from the guidance build.</param>
        /// <param name="LeaveFieldAllowed">True when a path may leave the field.</param>
        /// <returns>The split. The route itself is not changed.</returns>
        internal static Taken TakeUnbuilt
            (
            Route Route,
            IReadOnlyList<LifecyclePlanner.PassPlan> Plans,
            Boolean LeaveFieldAllowed
            )
        {
            Taken Result = new Taken();
            if ((Route == null) || (Plans == null))
            {
                return Result;
            }

            Int32 Count = Math.Min(Route.OrderedPasses.Count, Plans.Count);
            for (Int32 Index = 0; Index < Count; Index += 1)
            {
                LifecyclePlanner.PassPlan Plan = Plans[Index];
                Pass Pass = Route.OrderedPasses[Index];
                if (!WasNotBuilt(Plan))
                {
                    Result.Plans.Add(Plan);
                    Result.Passes.Add(Pass);
                    continue;
                }

                Result.FailedCount += 1;
                String Reason = RouteFailureReasons.Classify(
                    Plan.FailureReason,
                    LeaveFieldAllowed);
                Remember(Result.Cut, Result.CutReason, Pass.CutCells, Reason);
                Remember(Result.Fill, Result.FillReason, Pass.FillCells, Reason);
            }

            // A plan list longer than the route has no soil to return. Drop those slots.
            return Result;
        }

        /// <summary>
        /// Copies cell depth and remembers why that soil could not be routed.
        /// </summary>
        /// <param name="Cells">Destination depth list.</param>
        /// <param name="Reasons">Reason by cell. A later failure replaces an earlier one.</param>
        /// <param name="Source">Cells on the failed route.</param>
        /// <param name="Reason">Classified reason.</param>
        private static void Remember
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Dictionary<(Int32 Bx, Int32 By), String> Reasons,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Source,
            String Reason
            )
        {
            if (Source == null)
            {
                return;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Source)
            {
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                Cells.Add(Entry);
                Reasons[Entry.Cell] = Reason;
            }
        }
    }
}

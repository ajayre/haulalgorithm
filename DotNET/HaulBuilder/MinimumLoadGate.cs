using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Drops a published scraper haul that does not meet the publish floor.
    /// The cells are not moved onto another haul, so the end surface still shows them.
    /// A floor of zero leaves the list exactly as it was, including the top-up packing.
    /// </summary>
    internal static class MinimumLoadGate
    {
        /// <summary>How many hauls were removed, and the load they were carrying.</summary>
        internal sealed class DropResult
        {
            /// <summary>Hauls removed from the list.</summary>
            public Int32 Count;

            /// <summary>Sum of <see cref="Pass.LoadBcy"/> on the removed hauls.</summary>
            public Double LoadBcy;
        }

        /// <summary>
        /// Removes hauls under the floor. Finishing passes stay. A haul that still
        /// cuts or fills a road cell past the road tolerance stays, so the finish check can pass.
        /// </summary>
        /// <param name="Passes">Hauls rewritten in place. Null is nothing to do.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="Fraction">Minimum load as a fraction of the bowl. Zero disables the gate.</param>
        /// <returns>How many hauls were removed. Zero when the list was not touched.</returns>
        internal static DropResult Drop
            (
            List<Pass>? Passes,
            Double BowlBcy,
            Double Fraction
            )
        {
            DropResult Result = new DropResult();
            // Zero is today's plan. Do not rebuild the list, or a later identity check would see a copy.
            if ((Passes == null) || !(Fraction > 0.0) || !(BowlBcy > 0.0))
            {
                return Result;
            }

            Double Floor = Fraction * BowlBcy;
            List<Pass> Kept = new List<Pass>(Passes.Count);
            foreach (Pass Pass in Passes)
            {
                if (Pass == null)
                {
                    continue;
                }

                if (Pass.Finishing)
                {
                    Kept.Add(Pass);
                    continue;
                }

                if ((Pass.LoadBcy + 1e-6 < Floor) && !HasRoadMiss(Pass))
                {
                    Result.Count += 1;
                    Result.LoadBcy += Pass.LoadBcy;
                    continue;
                }

                Kept.Add(Pass);
            }

            if (Result.Count == 0)
            {
                return Result;
            }

            Passes.Clear();
            Passes.AddRange(Kept);
            return Result;
        }

        /// <summary>
        /// True when the haul still cuts or fills a road cell past the road tolerance.
        /// Those cells are what the finish check measures, so the floor does not drop them.
        /// </summary>
        /// <param name="Pass">Haul to test.</param>
        /// <returns>True when dropping the haul would leave a road cell unfinished.</returns>
        private static Boolean HasRoadMiss
            (
            Pass Pass
            )
        {
            return CellPastRoadTolerance(Pass.CutCells) || CellPastRoadTolerance(Pass.FillCells);
        }

        /// <summary>
        /// True when a cell is on the road mask and deeper than the road tolerance.
        /// </summary>
        /// <param name="Cells">Cut or fill cells on one haul.</param>
        /// <returns>True when one of those cells would fail the finish check.</returns>
        private static Boolean CellPastRoadTolerance
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells
            )
        {
            if ((Cells == null) || !(SmallLoadRules.RoadToleranceM > 0.0))
            {
                return false;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (SmallLoadRules.IsRoadCell(Entry.Cell.By, Entry.Cell.Bx)
                    && (Entry.DepthM > SmallLoadRules.RoadToleranceM))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

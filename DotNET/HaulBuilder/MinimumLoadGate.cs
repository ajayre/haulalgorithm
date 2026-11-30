using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Drops a published scraper haul that does not meet the minimum load,
    /// and any haul whose cut above the grade tolerance is zero.
    /// The cells stay off the haul, so a later remainder report can see them.
    /// The land plane is not a scraper load and is left alone.
    /// </summary>
    internal static class MinimumLoadGate
    {
        /// <summary>
        /// Depth that is still a cut when the grade tolerance is zero.
        /// </summary>
        private const Double DUST_M = 1e-6;

        /// <summary>
        /// Removes short hauls and hauls with no scrapable cut. A zero fraction
        /// keeps every haul that still has cut above the grade tolerance.
        /// </summary>
        /// <param name="Route">Route rewritten in place.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="Fraction">Minimum load as a fraction of the bowl. Zero disables that half of the gate.</param>
        /// <param name="GradeToleranceM">A cut at or under this is not scraper work, in metres.</param>
        /// <returns>How many hauls were removed.</returns>
        internal static Int32 Drop
            (
            Route Route,
            Double BowlBcy,
            Double Fraction,
            Double GradeToleranceM
            )
        {
            if ((Route == null) || (Route.OrderedPasses == null))
            {
                return 0;
            }

            Double Band = GradeToleranceM > 0.0 ? GradeToleranceM : DUST_M;
            Double Floor = (Fraction > 0.0) && (BowlBcy > 0.0) ? Fraction * BowlBcy : 0.0;
            List<Pass> Kept = new List<Pass>();
            Int32 Removed = 0;
            foreach (Pass Pass in Route.OrderedPasses)
            {
                if (Pass == null)
                {
                    Kept.Add(Pass);
                    continue;
                }

                if (Pass.Finishing)
                {
                    Kept.Add(Pass);
                    continue;
                }

                // A haul whose cells are all inside the grade tolerance is not a scraper load.
                if (!HasScrapableCut(Pass, Band))
                {
                    Removed += 1;
                    continue;
                }

                if ((Floor > 0.0) && (Pass.LoadBcy + 1e-6 < Floor) && !HasRoadMiss(Pass))
                {
                    // A short haul of a road cell would leave the finish check short. Keep it.
                    Removed += 1;
                    continue;
                }

                Kept.Add(Pass);
            }

            if (Removed == 0)
            {
                return 0;
            }

            Route.OrderedPasses.Clear();
            Route.OrderedPasses.AddRange(Kept);
            Route.Order = new List<Int32>();
            for (Int32 Index = 0; Index < Kept.Count; Index += 1)
            {
                Route.Order.Add(Index);
            }

            return Removed;
        }

        /// <summary>
        /// True when some cut cell is deeper than the grade tolerance.
        /// A booked load with no cells is left for the cycle check.
        /// </summary>
        /// <param name="Pass">Haul to test.</param>
        /// <param name="BandM">Grade tolerance in metres.</param>
        /// <returns>True when the haul still has scraper cut.</returns>
        private static Boolean HasScrapableCut
            (
            Pass Pass,
            Double BandM
            )
        {
            if ((Pass.CutCells == null) || (Pass.CutCells.Count == 0))
            {
                return Pass.LoadBcy > 1e-4;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
            {
                Double CellBand = BandM;
                if (SmallLoadRules.IsRoadCell(Entry.Cell.By, Entry.Cell.Bx)
                    && (SmallLoadRules.RoadToleranceM > 0.0))
                {
                    // A road cell inside the grade band can still be outside the road tolerance.
                    CellBand = SmallLoadRules.RoadToleranceM;
                }

                if (Entry.DepthM > CellBand)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when the haul still cuts or fills a road cell past the road tolerance.
        /// Those cells are what the finish check measures, so the minimum load does not drop them.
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
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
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

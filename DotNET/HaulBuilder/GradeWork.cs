using System;

namespace HaulBuilder
{
    /// <summary>
    /// The grade band is the line between scraper work and the land plane.
    /// Zero means the band is off and every existing depth test stays as it is.
    /// A road cell uses the road tolerance even when the band is on.
    /// </summary>
    internal static class GradeWork
    {
        /// <summary>Pan and owned-road cells sit above this height, in metres.</summary>
        private const Double ROAD_CELL_M = 1e-5;

        /// <summary>
        /// True when this run asked for a grade band.
        /// A search with no scope, or a band of zero, keeps today's tests.
        /// </summary>
        internal static Boolean BandIsOn => SmallLoadRules.GradeToleranceM > 0.0;

        /// <summary>
        /// True when the remaining depth is still scraper work.
        /// Without a band, the caller keeps its own epsilon and this is not used.
        /// </summary>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="DepthM">Remaining cut or fill, in metres.</param>
        /// <returns>True when a trace should count the cell.</returns>
        internal static Boolean IsScraperWork
            (
            Int32 By,
            Int32 Bx,
            Double DepthM
            )
        {
            return DepthM > BandFor(By, Bx);
        }

        /// <summary>
        /// True when the band is on and this depth is already inside it.
        /// Callers keep their epsilon test and add this, so a band of zero changes nothing.
        /// </summary>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="DepthM">Remaining cut or fill, in metres.</param>
        /// <returns>True when the cell should be skipped.</returns>
        internal static Boolean Reject
            (
            Int32 By,
            Int32 Bx,
            Double DepthM
            )
        {
            if (!BandIsOn)
            {
                return false;
            }

            return !IsScraperWork(By, Bx, DepthM);
        }

        /// <summary>
        /// The band for one cell, in metres.
        /// Road cells keep the road tolerance. Other cells keep the grade band.
        /// </summary>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <returns>The tolerance that cell is judged against.</returns>
        internal static Double BandFor
            (
            Int32 By,
            Int32 Bx
            )
        {
            if (SmallLoadRules.IsRoadCell(By, Bx))
            {
                Double Road = SmallLoadRules.RoadToleranceM;
                if (Road > 0.0)
                {
                    return Road;
                }
            }

            return SmallLoadRules.GradeToleranceM;
        }

        /// <summary>
        /// The band for one cell, or the finish tolerance when the band is off.
        /// </summary>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="FallbackM">Finish tolerance in metres. Used when the band is off.</param>
        /// <returns>The depth that still counts as work.</returns>
        internal static Double BandMetres
            (
            Int32 By,
            Int32 Bx,
            Double FallbackM
            )
        {
            if (!BandIsOn)
            {
                return FallbackM;
            }

            return BandFor(By, Bx);
        }

        /// <summary>
        /// Marks pan and owned road cells so they stay on the road tolerance.
        /// Open field keeps the grade band. A run with the band off ignores the call.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Surface">Road and pad surface. Null when this run has no road.</param>
        /// <param name="RoadToleranceM">Road tolerance in metres. This is <see cref="HaulBuilderOptions.ToleranceMm"/>.</param>
        internal static void BindRoadTolerance
            (
            Grid Grid,
            RoadPadSurface Surface,
            Double RoadToleranceM
            )
        {
            if (!BandIsOn || (Grid == null) || (Surface == null) || !(RoadToleranceM > 0.0))
            {
                return;
            }

            // Only the raised works stay on the road tolerance. The open field uses the band.
            BindRoadCells(Grid, Surface, RoadToleranceM);
        }

        /// <summary>
        /// Records pan and owned road cells for the publish floor.
        /// The search does not read this while the band is off. The floor does,
        /// so a short haul of a road cell is not dropped on a finish job.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Surface">Road and pad surface. Null when this run has no road.</param>
        /// <param name="RoadToleranceM">Road tolerance in metres.</param>
        internal static void MarkRoadCells
            (
            Grid Grid,
            RoadPadSurface Surface,
            Double RoadToleranceM
            )
        {
            if ((Grid == null) || (Surface == null) || !(RoadToleranceM > 0.0))
            {
                return;
            }

            // The band-on path already stored this mask. Storing it again is the same mask.
            BindRoadCells(Grid, Surface, RoadToleranceM);
        }

        /// <summary>
        /// Writes the road mask onto this run's snapshot.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Surface">Road and pad surface.</param>
        /// <param name="RoadToleranceM">Road tolerance in metres.</param>
        private static void BindRoadCells
            (
            Grid Grid,
            RoadPadSurface Surface,
            Double RoadToleranceM
            )
        {
            Boolean[,] RoadCell = new Boolean[Grid.Height, Grid.Width];
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    Boolean Pan = Surface.PanM[By, Bx] > ROAD_CELL_M;
                    Boolean Owned = Surface.OwnerIndex[By, Bx] >= 0;
                    RoadCell[By, Bx] = Pan || Owned;
                }
            }

            SmallLoadRules.UseRoadTolerance(RoadCell, RoadToleranceM);
        }

        /// <summary>
        /// Zeroes every cell the land plane owns, so a later trace treats it as a miss.
        /// A band of zero leaves the array alone.
        /// </summary>
        /// <param name="Depth">Remaining depth. Cells within the band are set to zero.</param>
        internal static void ReleaseFinished
            (
            Double[,] Depth
            )
        {
            if ((Depth == null) || !BandIsOn)
            {
                return;
            }

            Int32 Height = Depth.GetLength(0);
            Int32 Width = Depth.GetLength(1);
            for (Int32 By = 0; By < Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    DropFinished(Depth, By, Bx);
                }
            }
        }

        /// <summary>
        /// Zeroes one cell when its remainder is inside the band.
        /// A band of zero leaves the value alone.
        /// </summary>
        /// <param name="Depth">Remaining depth.</param>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        internal static void DropFinished
            (
            Double[,] Depth,
            Int32 By,
            Int32 Bx
            )
        {
            if ((Depth == null) || !BandIsOn)
            {
                return;
            }

            if ((By < 0) || (Bx < 0) || (By >= Depth.GetLength(0)) || (Bx >= Depth.GetLength(1)))
            {
                return;
            }

            if (Depth[By, Bx] <= BandFor(By, Bx))
            {
                Depth[By, Bx] = 0.0;
            }
        }

        /// <summary>
        /// Drops cells the band already calls done.
        /// The input list is returned unchanged when the band is off.
        /// </summary>
        /// <param name="Cells">Cut or fill scraps a cleanup pack might haul.</param>
        /// <returns>The cells that are still scraper work.</returns>
        internal static System.Collections.Generic.List<((Int32 Bx, Int32 By) Cell, Double DepthM)> OnlyScraper
            (
            System.Collections.Generic.List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            if ((Cells == null) || !BandIsOn)
            {
                return Cells;
            }

            System.Collections.Generic.List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Kept =
                new System.Collections.Generic.List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                if (IsScraperWork(Entry.Cell.By, Entry.Cell.Bx, Entry.DepthM))
                {
                    Kept.Add(Entry);
                }
            }

            return Kept;
        }
    }
}

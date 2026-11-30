namespace HaulBuilder
{
    /// <summary>
    /// The grade tolerance is the line between scraper work and the land plane.
    /// A cell at or under that band is done. The scraper does not count it as a hit.
    /// </summary>
    internal static class GradeWork
    {
        /// <summary>
        /// Numeric dust, used when this run did not set a grade tolerance.
        /// </summary>
        private const Double DUST_M = 1e-6;

        /// <summary>
        /// True when the remaining depth is still scraper work.
        /// Without a scoped tolerance, only numeric dust is ignored.
        /// </summary>
        /// <param name="DepthM">Remaining cut or fill, in metres.</param>
        /// <returns>True when a trace should count the cell as a hit.</returns>
        internal static Boolean IsScraperWork
            (
            Double DepthM
            )
        {
            return DepthM > BandM();
        }

        /// <summary>
        /// True when this cell is still scraper work.
        /// A road cell uses the road tolerance. Every other cell uses the grade tolerance.
        /// </summary>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="DepthM">Remaining cut or fill, in metres.</param>
        /// <returns>True when a trace should count the cell as a hit.</returns>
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
        /// Marks the cells a road job must finish to the road tolerance.
        /// The finish check measures every field cell, and the pan, so the grade band does not apply to them.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Surface">Road and pad surface for this run.</param>
        /// <param name="RoadToleranceM">Road tolerance in metres.</param>
        internal static void BindRoadTolerance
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

            Boolean[,] RoadCell = new Boolean[Grid.Height, Grid.Width];
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    Boolean Pan = Surface.PanM[By, Bx] > DUST_M;
                    Boolean Owned = Surface.OwnerIndex[By, Bx] >= 0;
                    Boolean OnWorks = Surface.RelM[By, Bx] > DUST_M;
                    // The finish check holds this cell to the road tolerance, pan or not.
                    Boolean FinishCell = Grid.Valid[By, Bx] && !Surface.Excluded[By, Bx];
                    RoadCell[By, Bx] = Pan || Owned || OnWorks || FinishCell;
                }
            }

            SmallLoadRules.UseRoadTolerance(RoadCell, RoadToleranceM);
        }

        /// <summary>
        /// Zeroes every cell the land plane owns, so a later trace treats it as a miss.
        /// </summary>
        /// <param name="Depth">Remaining depth. Cells within the band are set to zero.</param>
        internal static void ReleaseFinished
            (
            Double[,] Depth
            )
        {
            if ((Depth == null) || !SmallLoadRules.IsActive)
            {
                return;
            }

            Int32 Height = Depth.GetLength(0);
            Int32 Width = Depth.GetLength(1);
            for (Int32 By = 0; By < Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    if (Depth[By, Bx] <= BandFor(By, Bx))
                    {
                        Depth[By, Bx] = 0.0;
                    }
                }
            }
        }

        /// <summary>
        /// The band for one cell, in metres.
        /// Road cells keep the road tolerance. Other cells keep the grade tolerance.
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

            return BandM();
        }

        /// <summary>
        /// The band for this run, in metres. Dust when no scope is set.
        /// </summary>
        /// <returns>The grade tolerance, or numeric dust.</returns>
        private static Double BandM()
        {
            if (!SmallLoadRules.IsActive)
            {
                return DUST_M;
            }

            Double Band = SmallLoadRules.GradeToleranceM;
            return Band > 0.0 ? Band : DUST_M;
        }
    }
}

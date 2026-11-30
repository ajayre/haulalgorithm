using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Builds scraper hauls from soil the earlier stages left above the grade tolerance.
    /// A haul under the minimum load is not returned. That soil stays residue.
    /// </summary>
    internal static class ResidueSweep
    {
        /// <summary>
        /// A pack this small stays one call. Above it the field is tiled.
        /// </summary>
        private const Int32 SINGLE_PACK_CELLS = 1500;

        /// <summary>
        /// Tile width in cells. One tile holds about a bowl, so the packer stays cheap.
        /// </summary>
        private const Int32 TILE_CELLS = 32;

        /// <summary>
        /// Packs one round of residue. The caller appends the hauls and can ask again,
        /// because a cell deeper than one pass still has soil.
        /// </summary>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Route">Hauls already published. Their cells are not residue.</param>
        /// <param name="Options">Grade tolerance, bowl, and minimum load.</param>
        /// <returns>Hauls that meet the minimum load. Empty when nothing qualifies.</returns>
        internal static List<Pass> Collect
            (
            Grid Grid,
            Route Route,
            HaulBuilderOptions Options
            )
        {
            List<Pass> Empty = new List<Pass>();
            if ((Grid == null) || (Route == null) || (Options == null) || (Route.OrderedPasses == null))
            {
                return Empty;
            }

            Double Swell = Options.SwellFactor > 0.0 ? Options.SwellFactor : 1.0;
            Double Bowl = Options.ScraperCapacityLcy / Swell;
            if (!(Bowl > 0.0))
            {
                return Empty;
            }

            Double GradeM = Options.Optimization.GradeToleranceMm > 0.0
                ? Options.Optimization.GradeToleranceMm / 1000.0
                : 0.0;
            Double MaxDepthM = Grid.MaxDepthMm > 0.0 ? Grid.MaxDepthMm / 1000.0 : 0.061;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Offer(Grid, Route.OrderedPasses, GradeM, MaxDepthM, Cut, Fill);
            if ((Cut.Count == 0) || (Fill.Count == 0))
            {
                return Empty;
            }

            Double ReachM = SmallLoadRules.ReachMetres(
                Options.Optimization.MultiPassReachFt,
                Options.MinimumTurningDiameterFt);
            // The leftover packer walks every piece against every other piece.
            // A small residue can afford that. A large residue uses the line sweep,
            // one tile at a time, which stays linear in the cells.
            List<Pass> Built = Cut.Count <= SINGLE_PACK_CELLS
                ? PackSmall(Grid, Route, Options, Cut, Fill, Bowl, ReachM)
                : SweepTiles(Grid, Route, Options, Cut, Fill, Bowl);
            Double Floor = Options.Optimization.MinTripLoadPct > 0.0
                ? Options.Optimization.MinTripLoadPct * Bowl
                : 0.0;
            List<Pass> Kept = new List<Pass>();
            foreach (Pass Pass in Built)
            {
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                // Below the minimum the cells stay on the grid as residue.
                // A road cell past the road tolerance is kept anyway, or the finish check fails.
                if ((Floor > 0.0) && (Pass.LoadBcy + 1e-6 < Floor) && !RoadMiss(Pass))
                {
                    continue;
                }

                if (!AboveTolerance(Pass.CutCells, GradeM))
                {
                    continue;
                }

                Pass.SoilSource = RouteSoilSource.SweepUp;
                Pass.Finishing = false;
                Kept.Add(Pass);
            }

            return Kept;
        }

        /// <summary>
        /// Packs a small residue with the leftover packer, then sweeps what it left.
        /// </summary>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Route">Hauls already published. Their heading aims the sweep.</param>
        /// <param name="Options">Blade width and sweep count.</param>
        /// <param name="Cut">Cut offered.</param>
        /// <param name="Fill">Fill offered.</param>
        /// <param name="Bowl">Bowl capacity in bank cubic yards.</param>
        /// <param name="ReachM">How far a trip may reach for another piece.</param>
        /// <returns>Hauls from the packer and the line sweep.</returns>
        private static List<Pass> PackSmall
            (
            Grid Grid,
            Route Route,
            HaulBuilderOptions Options,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Double Bowl,
            Double ReachM
            )
        {
            LeftoverPacker.CellPackResult Packed = LeftoverPacker.PackCells(
                Grid,
                Cut,
                Fill,
                Bowl,
                ReachM);
            CleanupSweeps.Outcome Swept = SweepLines(
                Grid,
                Route,
                Options,
                Packed.UnusedCut,
                Packed.UnusedFill,
                Bowl);
            List<Pass> Built = new List<Pass>();
            Built.AddRange(Packed.Passes);
            Built.AddRange(Swept.Passes);
            return Built;
        }

        /// <summary>
        /// Sweeps a large residue one tile at a time. The packer is not used.
        /// </summary>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Route">Hauls already published. Their heading aims the sweep.</param>
        /// <param name="Options">Blade width and sweep count.</param>
        /// <param name="Cut">Cut offered.</param>
        /// <param name="Fill">Fill offered.</param>
        /// <param name="Bowl">Bowl capacity in bank cubic yards.</param>
        /// <returns>Hauls from the tiles.</returns>
        private static List<Pass> SweepTiles
            (
            Grid Grid,
            Route Route,
            HaulBuilderOptions Options,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Double Bowl
            )
        {
            Dictionary<(Int32 Tx, Int32 Ty), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> CutTiles =
                new Dictionary<(Int32 Tx, Int32 Ty), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            Dictionary<(Int32 Tx, Int32 Ty), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> FillTiles =
                new Dictionary<(Int32 Tx, Int32 Ty), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            Bin(CutTiles, Cut);
            Bin(FillTiles, Fill);
            HashSet<(Int32 Tx, Int32 Ty)> Tiles = new HashSet<(Int32 Tx, Int32 Ty)>();
            foreach ((Int32 Tx, Int32 Ty) Key in CutTiles.Keys)
            {
                Tiles.Add(Key);
            }

            foreach ((Int32 Tx, Int32 Ty) Key in FillTiles.Keys)
            {
                Tiles.Add(Key);
            }

            List<Pass> Built = new List<Pass>();
            foreach ((Int32 Tx, Int32 Ty) Key in Tiles)
            {
                if (!CutTiles.TryGetValue(Key, out List<((Int32 Bx, Int32 By) Cell, Double DepthM)> TileCut)
                    || !FillTiles.TryGetValue(Key, out List<((Int32 Bx, Int32 By) Cell, Double DepthM)> TileFill))
                {
                    // A tile with only cut or only fill cannot make a haul.
                    continue;
                }

                CleanupSweeps.Outcome Swept = SweepLines(
                    Grid,
                    Route,
                    Options,
                    TileCut,
                    TileFill,
                    Bowl);
                Built.AddRange(Swept.Passes);
            }

            return Built;
        }

        /// <summary>
        /// Builds straight hauls from cells the packer did not take.
        /// </summary>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Route">Hauls already published. Their heading aims the sweep.</param>
        /// <param name="Options">Blade width and sweep count.</param>
        /// <param name="Cut">Cut still loose.</param>
        /// <param name="Fill">Fill still loose.</param>
        /// <param name="Bowl">Bowl capacity in bank cubic yards.</param>
        /// <returns>The line-sweep outcome.</returns>
        private static CleanupSweeps.Outcome SweepLines
            (
            Grid Grid,
            Route Route,
            HaulBuilderOptions Options,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Double Bowl
            )
        {
            return CleanupSweeps.Build(
                Grid,
                Cut,
                Fill,
                CleanupSweeps.ApproachHeadingDeg(Route.OrderedPasses, Grid),
                SmallLoadRules.TurningRadiusM,
                Math.Max(Grid.GridSizeM, Options.BladeWidthMm / 1000.0),
                SmallLoadRules.MaxCleanupSweeps,
                Bowl);
        }

        /// <summary>
        /// Puts each cell into the tile that contains it.
        /// </summary>
        /// <param name="Tiles">Tiles being filled.</param>
        /// <param name="Cells">Cells to bin.</param>
        private static void Bin
            (
            Dictionary<(Int32 Tx, Int32 Ty), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Tiles,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                (Int32 Tx, Int32 Ty) Key = (Entry.Cell.Bx / TILE_CELLS, Entry.Cell.By / TILE_CELLS);
                if (!Tiles.TryGetValue(Key, out List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Tile))
                {
                    Tile = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                    Tiles[Key] = Tile;
                }

                Tile.Add(Entry);
            }
        }

        /// <summary>
        /// Offers the scrapable part of each unfinished cell, one pass deep.
        /// </summary>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Passes">Hauls already published.</param>
        /// <param name="GradeM">Grade tolerance in metres.</param>
        /// <param name="MaxDepthM">Deepest one pass may take.</param>
        /// <param name="Cut">Cut offered to the packer.</param>
        /// <param name="Fill">Fill offered to the packer.</param>
        private static void Offer
            (
            Grid Grid,
            IReadOnlyList<Pass> Passes,
            Double GradeM,
            Double MaxDepthM,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> HauledCut = new Dictionary<(Int32, Int32), Double>();
            Dictionary<(Int32 Bx, Int32 By), Double> HauledFill = new Dictionary<(Int32, Int32), Double>();
            foreach (Pass Pass in Passes)
            {
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                Add(HauledCut, Pass.CutCells);
                Add(HauledFill, Pass.FillCells);
            }

            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    Double Delta = Grid.Existing[By, Bx] - Grid.Target[By, Bx];
                    Double DesignCut = Delta > 0.0 ? Delta : 0.0;
                    Double DesignFill = Delta < 0.0 ? -Delta : 0.0;
                    HauledCut.TryGetValue((Bx, By), out Double TookCut);
                    HauledFill.TryGetValue((Bx, By), out Double TookFill);
                    Double LeftCut = DesignCut - TookCut;
                    Double LeftFill = DesignFill - TookFill;
                    if (LeftCut < 0.0)
                    {
                        LeftCut = 0.0;
                    }

                    if (LeftFill < 0.0)
                    {
                        LeftFill = 0.0;
                    }

                    // A road cell is still scraper work down to the road tolerance.
                    Double CellBand = GradeM;
                    if (SmallLoadRules.IsRoadCell(By, Bx) && (SmallLoadRules.RoadToleranceM > 0.0))
                    {
                        CellBand = SmallLoadRules.RoadToleranceM;
                    }

                    // Inside the band the land plane finishes the cell.
                    if (LeftCut > CellBand)
                    {
                        Cut.Add(((Bx, By), Math.Min(LeftCut, MaxDepthM)));
                    }

                    if (LeftFill > CellBand)
                    {
                        Fill.Add(((Bx, By), Math.Min(LeftFill, MaxDepthM)));
                    }
                }
            }
        }

        /// <summary>
        /// True when a cut cell is still past the grade tolerance.
        /// </summary>
        /// <param name="Cells">Cut cells on one haul.</param>
        /// <param name="GradeM">Grade tolerance in metres. Zero uses numeric dust.</param>
        /// <returns>True when the haul has scraper cut.</returns>
        private static Boolean AboveTolerance
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double GradeM
            )
        {
            if (Cells == null)
            {
                return false;
            }

            Double Band = GradeM > 0.0 ? GradeM : 1e-6;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Double CellBand = Band;
                if (SmallLoadRules.IsRoadCell(Entry.Cell.By, Entry.Cell.Bx)
                    && (SmallLoadRules.RoadToleranceM > 0.0))
                {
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
        /// True when the haul still moves a road cell past the road tolerance.
        /// The finish check measures that cell, so the minimum load does not discard it.
        /// </summary>
        /// <param name="Pass">Haul the sweep built.</param>
        /// <returns>True when the haul must be kept.</returns>
        private static Boolean RoadMiss
            (
            Pass Pass
            )
        {
            return PastRoad(Pass.CutCells) || PastRoad(Pass.FillCells);
        }

        /// <summary>
        /// True when a cell is on the road mask and deeper than the road tolerance.
        /// </summary>
        /// <param name="Cells">Cut or fill cells.</param>
        /// <returns>True when one cell would fail the finish check.</returns>
        private static Boolean PastRoad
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

        /// <summary>
        /// Adds a haul's cells into a depth map. A second visit stacks.
        /// </summary>
        /// <param name="Into">Depth already hauled.</param>
        /// <param name="Cells">Cells on one haul.</param>
        private static void Add
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Into,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            if (Cells == null)
            {
                return;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Into.TryGetValue(Entry.Cell, out Double Have);
                Into[Entry.Cell] = Have + Entry.DepthM;
            }
        }
    }
}

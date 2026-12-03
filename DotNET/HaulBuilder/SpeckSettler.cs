using System;
using System.Collections.Generic;
using System.Collections;

namespace HaulBuilder
{
    /// <summary>
    /// Removes routes that move less than one percent of the bowl. A speck joins a route
    /// that already passes within reach when that route has room in the bowl. Otherwise,
    /// if every cell is inside the land-plane band, the soil goes to the finishing pass.
    /// </summary>
    internal static class SpeckSettler
    {
        /// <summary>
        /// Merges or finishes specks. The list is updated in place. Hosts stay in their
        /// original order. The finishing pass, when there is one, is last.
        /// </summary>
        /// <param name="Passes">Routes in drive order. Updated in place.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity. Zero does nothing.</param>
        /// <param name="ReachM">How close a host route must pass, in metres.</param>
        /// <param name="LandPlaneM">Deepest move the land plane may take, in metres.</param>
        /// <returns>True when a route was merged or handed to finishing.</returns>
        internal static Boolean Settle
            (
            List<Pass> Passes,
            Grid Grid,
            Double BowlBcy,
            Double ReachM,
            Double LandPlaneM
            )
        {
            if ((Passes == null) || (Grid == null) || !(BowlBcy > 0.0))
            {
                return false;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            Double Limit = RouteSoilBalance.TINY_LOAD_FRACTION * BowlBcy;
            List<Pass> FinishingCuts = new List<Pass>();
            Boolean Changed = false;
            Boolean Progress = true;
            while (Progress)
            {
                Progress = false;
                for (Int32 Index = 0; Index < Passes.Count; Index += 1)
                {
                    Pass Speck = Passes[Index];
                    if (!IsSpeck(Speck, CutPer, Limit))
                    {
                        continue;
                    }

                    Int32 Host = NearestHost(Passes, Index, Speck, Grid, ReachM, BowlBcy, CutPer);
                    if (Host >= 0)
                    {
                        Passes[Host] = Merge(Passes[Host], Speck, Grid, CutPer);
                        Passes.RemoveAt(Index);
                        Changed = true;
                        Progress = true;
                        break;
                    }

                    if (WithinBand(Speck, LandPlaneM))
                    {
                        FinishingCuts.Add(Speck);
                        Passes.RemoveAt(Index);
                        Changed = true;
                        Progress = true;
                        break;
                    }
                }
            }

            if (FinishingCuts.Count == 0)
            {
                return Changed;
            }

            Pass Finished = BuildFinishing(FinishingCuts, Grid, CutPer, FillPer);
            if (Finished == null)
            {
                // Could not balance the band. Put the routes back so the soil is not dropped.
                Passes.AddRange(FinishingCuts);
                return Changed;
            }

            Passes.Add(Finished);
            return true;
        }

        /// <summary>
        /// True when the route is a scraper speck: some soil, under one percent of the bowl, not already finishing.
        /// </summary>
        /// <param name="Pass">Route to test.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="LimitBcy">One percent of the bowl.</param>
        /// <returns>True when the route should be merged or finished.</returns>
        private static Boolean IsSpeck
            (
            Pass Pass,
            Double CutPer,
            Double LimitBcy
            )
        {
            if ((Pass == null) || Pass.Finishing)
            {
                return false;
            }

            Double CutBcy = Volume(Pass.CutCells, CutPer);
            return (CutBcy > 0.0) && (CutBcy < LimitBcy);
        }

        /// <summary>
        /// Index of the closest route that passes within reach and can hold the speck.
        /// </summary>
        /// <param name="Passes">Routes.</param>
        /// <param name="SpeckIndex">Index of the speck. It is not a host of itself.</param>
        /// <param name="Speck">The speck.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="ReachM">Reach in metres.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <returns>The host index, or -1 when no route can take it.</returns>
        private static Int32 NearestHost
            (
            List<Pass> Passes,
            Int32 SpeckIndex,
            Pass Speck,
            Grid Grid,
            Double ReachM,
            Double BowlBcy,
            Double CutPer
            )
        {
            Double SpeckBcy = Volume(Speck.CutCells, CutPer);
            Int32 Best = -1;
            Double BestDistance = Double.MaxValue;
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                if (Index == SpeckIndex)
                {
                    continue;
                }

                Pass Host = Passes[Index];
                if ((Host == null) || Host.Finishing)
                {
                    continue;
                }

                Double HostBcy = Volume(Host.CutCells, CutPer);
                // A speck is not a host. Two specks would still be under the bar.
                if ((HostBcy <= 0.0) || (HostBcy < (RouteSoilBalance.TINY_LOAD_FRACTION * BowlBcy)))
                {
                    continue;
                }

                if ((HostBcy + SpeckBcy) > (BowlBcy + RouteSoilBalance.TOLERANCE_BCY))
                {
                    continue;
                }

                Double Distance = NearestMetres(Host, Speck, Grid);
                if (Distance > ReachM)
                {
                    continue;
                }

                if (Distance < BestDistance)
                {
                    BestDistance = Distance;
                    Best = Index;
                }
            }

            return Best;
        }

        /// <summary>
        /// Distance from the nearest cell of the host to the nearest cell of the speck.
        /// </summary>
        /// <param name="Host">Route that might take the soil.</param>
        /// <param name="Speck">Route being absorbed.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Metres.</returns>
        private static Double NearestMetres
            (
            Pass Host,
            Pass Speck,
            Grid Grid
            )
        {
            Double Best = Double.MaxValue;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) From in CellsOf(Speck))
            {
                (Double X, Double Y) At = Grid.CellCenterXy(From.Cell.Bx, From.Cell.By);
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) To in CellsOf(Host))
                {
                    (Double X, Double Y) Other = Grid.CellCenterXy(To.Cell.Bx, To.Cell.By);
                    Double Dx = Other.X - At.X;
                    Double Dy = Other.Y - At.Y;
                    Double Dist = (Dx * Dx) + (Dy * Dy);
                    if (Dist < Best)
                    {
                        Best = Dist;
                    }
                }
            }

            if (Best == Double.MaxValue)
            {
                return Double.MaxValue;
            }

            return Math.Sqrt(Best);
        }

        /// <summary>
        /// Cut cells, then fill cells.
        /// </summary>
        /// <param name="Pass">Route.</param>
        /// <returns>The cells.</returns>
        private static IEnumerable<((Int32 Bx, Int32 By) Cell, Double DepthM)> CellsOf
            (
            Pass Pass
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
            {
                yield return Entry;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
            {
                yield return Entry;
            }
        }

        /// <summary>
        /// Cell counts of the cut pieces, in drive order.
        /// Null when the haul was not marked, so the pieces are not invented.
        /// </summary>
        /// <param name="Pass">Haul that may carry piece ends.</param>
        /// <returns>The sizes, or null when the mark is missing or does not cover the cut.</returns>
        private static List<Int32>? PieceSizesOf
            (
            Pass Pass
            )
        {
            if ((Pass == null) || (Pass.CutCells == null) || (Pass.CutCells.Count == 0)
                || (Pass.CutPieceEnds == null) || (Pass.CutPieceEnds.Count == 0)
                || (Pass.CutPieceEnds[Pass.CutPieceEnds.Count - 1] != Pass.CutCells.Count))
            {
                return null;
            }

            List<Int32> Sizes = new List<Int32>();
            Int32 Start = 0;
            foreach (Int32 End in Pass.CutPieceEnds)
            {
                Int32 Size = End - Start;
                if (Size > 0)
                {
                    Sizes.Add(Size);
                }

                Start = End;
            }

            return Sizes.Count == 0 ? null : Sizes;
        }

        /// <summary>
        /// Appends the speck's soil onto the host and rebuilds that route.
        /// </summary>
        /// <param name="Host">Route that keeps the soil.</param>
        /// <param name="Speck">Route being absorbed.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <returns>The combined route.</returns>
        private static Pass Merge
            (
            Pass Host,
            Pass Speck,
            Grid Grid,
            Double CutPer
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Host.CutCells);
            Cut.AddRange(Speck.CutCells);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Host.FillCells);
            Fill.AddRange(Speck.FillCells);
            // The host's pieces stay in front. The speck is the piece or pieces the planner already chose.
            List<Int32>? PieceSizes = PieceSizesOf(Host);
            if (PieceSizes != null)
            {
                List<Int32>? SpeckSizes = PieceSizesOf(Speck);
                if (SpeckSizes != null)
                {
                    PieceSizes.AddRange(SpeckSizes);
                }
                else if ((Speck.CutCells != null) && (Speck.CutCells.Count > 0))
                {
                    PieceSizes.Add(Speck.CutCells.Count);
                }
            }

            (Int32 Bx, Int32 By) BeforeFirst = Cut[0].Cell;
            (Int32 Bx, Int32 By) BeforeLast = Cut[Cut.Count - 1].Cell;
            Int32 BeforeCount = Cut.Count;
            Pass Built = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                Volume(Cut, CutPer),
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            if (PieceSizes != null)
            {
                Built.MarkCutPieces(PieceSizes);
                if ((BeforeCount >= 2)
                    && (Built.CutCells.Count == BeforeCount)
                    && Built.CutCells[0].Cell.Equals(BeforeLast)
                    && Built.CutCells[Built.CutCells.Count - 1].Cell.Equals(BeforeFirst)
                    && !BeforeFirst.Equals(BeforeLast))
                {
                    Built.ReverseCutPieces();
                }
            }

            Built.Stage = Host.Stage;
            Built.RibbonOrder = Host.RibbonOrder;
            Built.StackedLifts = Host.StackedLifts || Speck.StackedLifts;
            Built.Finishing = false;
            Built.SoilSource = Host.SoilSource;
            Built.LastTouchedRoute = Host.LastTouchedRoute;
            Built.CutHeadingDeg = Host.CutHeadingDeg;
            Built.FillHeadingDeg = Host.FillHeadingDeg;
            BladeUpCap.NoteCutAssembly(Built, Grid, "speck merge");
            return Built;
        }

        /// <summary>
        /// True when every positive cut and fill depth is inside the land-plane band.
        /// </summary>
        /// <param name="Pass">Route to test.</param>
        /// <param name="LandPlaneM">Band in metres.</param>
        /// <returns>True when the land plane can take the route.</returns>
        private static Boolean WithinBand
            (
            Pass Pass,
            Double LandPlaneM
            )
        {
            if ((Pass.CutCells.Count == 0) || (Pass.FillCells.Count == 0))
            {
                return false;
            }

            return WithinBand(Pass.CutCells, LandPlaneM) && WithinBand(Pass.FillCells, LandPlaneM);
        }

        /// <summary>
        /// True when every positive depth in the list is inside the band.
        /// </summary>
        /// <param name="Cells">Cell depths.</param>
        /// <param name="LandPlaneM">Band in metres.</param>
        /// <returns>True when none of the cells are deeper than the band.</returns>
        private static Boolean WithinBand
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double LandPlaneM
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Depth = new Dictionary<(Int32 Bx, Int32 By), Double>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                Depth.TryGetValue(Entry.Cell, out Double Have);
                Depth[Entry.Cell] = Have + Entry.DepthM;
            }

            if (Depth.Count == 0)
            {
                return false;
            }

            foreach (Double Value in Depth.Values)
            {
                if (Value > (LandPlaneM + 1e-6))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Builds one finishing pass from the specks that the land plane will take.
        /// </summary>
        /// <param name="Specks">Routes being handed over.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="FillPer">Fill bank cubic yards per metre.</param>
        /// <returns>The finishing pass, or null when the two sides cannot be balanced.</returns>
        private static Pass BuildFinishing
            (
            List<Pass> Specks,
            Grid Grid,
            Double CutPer,
            Double FillPer
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (Pass Speck in Specks)
            {
                Cut.AddRange(Speck.CutCells);
                Fill.AddRange(Speck.FillCells);
            }

            Double Target = Math.Min(Volume(Cut, CutPer), Volume(Fill, FillPer));
            if (!(Target > 0.0))
            {
                return null;
            }

            Shave(Cut, CutPer, Target);
            Shave(Fill, FillPer, Target);
            if ((Cut.Count == 0) || (Fill.Count == 0))
            {
                return null;
            }

            Pass Built = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                Volume(Cut, CutPer),
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Built.Stage = HaulStage.Flow;
            Built.Finishing = true;
            Built.RibbonOrder = true;
            Built.SoilSource = RouteSoilSource.Leftover;
            return Built;
        }

        /// <summary>
        /// Drops depth from the end of a list until the volume is the target.
        /// </summary>
        /// <param name="Cells">Cells. Trimmed in place.</param>
        /// <param name="Per">Bank cubic yards per metre.</param>
        /// <param name="KeepBcy">Volume to keep.</param>
        private static void Shave
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double Per,
            Double KeepBcy
            )
        {
            if (Per <= 0.0)
            {
                return;
            }

            Double Extra = Volume(Cells, Per) - KeepBcy;
            for (Int32 Index = Cells.Count - 1; (Index >= 0) && (Extra > 1e-8); Index -= 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                Double CellBcy = Entry.DepthM * Per;
                if (CellBcy <= (Extra + 1e-8))
                {
                    Extra -= CellBcy;
                    Cells.RemoveAt(Index);
                    continue;
                }

                Cells[Index] = (Entry.Cell, Entry.DepthM - (Extra / Per));
                Extra = 0.0;
            }
        }

        /// <summary>
        /// Sums positive depth into bank cubic yards.
        /// </summary>
        /// <param name="Cells">Cells.</param>
        /// <param name="Per">Bank cubic yards per metre.</param>
        /// <returns>Bank cubic yards.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double Per
            )
        {
            Double Sum = 0.0;
            if (Cells == null)
            {
                return Sum;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM > 0.0)
                {
                    Sum += Entry.DepthM * Per;
                }
            }

            return Sum;
        }
    }
}

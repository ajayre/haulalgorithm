using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Breaks a haul whose cut is several detached pieces into one haul per piece.
    /// A published haul is one loading sequence. Cells that meet at a side or a
    /// corner stay together, because the blade can step across that corner.
    /// </summary>
    internal static class HaulSequenceSplitter
    {
        /// <summary>
        /// Depth below which a cell is empty, in metres.
        /// </summary>
        private const Double DEPTH_EPSILON_M = 1e-6;

        /// <summary>
        /// Replaces any multi-piece haul on the route with one haul per cut piece.
        /// A finishing pass is the land plane and is left as it is.
        /// </summary>
        /// <param name="Route">Route whose passes are rewritten in place.</param>
        /// <param name="Grid">Field grid. Supplies the bank-volume conversion.</param>
        /// <returns>True when at least one haul was split.</returns>
        internal static Boolean Apply
            (
            Route Route,
            Grid Grid
            )
        {
            if ((Route == null) || (Route.OrderedPasses == null) || (Grid == null))
            {
                return false;
            }

            List<Pass> Rewritten = new List<Pass>();
            Boolean Changed = false;
            foreach (Pass Pass in Route.OrderedPasses)
            {
                List<Pass> Parts = Split(Pass, Grid);
                if (Parts.Count != 1)
                {
                    Changed = true;
                }

                Rewritten.AddRange(Parts);
            }

            if (!Changed)
            {
                return false;
            }

            // The drive order is the order the pieces already had inside each haul.
            Route.OrderedPasses.Clear();
            Route.OrderedPasses.AddRange(Rewritten);
            Route.Order = new List<Int32>();
            for (Int32 Index = 0; Index < Rewritten.Count; Index += 1)
            {
                Route.Order.Add(Index);
            }

            return true;
        }

        /// <summary>
        /// How many separate cut pieces a haul holds. Corner-touching cells count as one piece.
        /// </summary>
        /// <param name="Cells">Cut cells in any order.</param>
        /// <returns>The number of pieces. Zero when there are no cells.</returns>
        internal static Int32 CutPieceCount
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            return PiecesOf(Cells).Count;
        }

        /// <summary>
        /// Splits one haul. A single piece is returned unchanged, so a haul that is
        /// already one sequence keeps its geometry.
        /// </summary>
        /// <param name="Pass">The haul.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>One haul per cut piece.</returns>
        private static List<Pass> Split
            (
            Pass Pass,
            Grid Grid
            )
        {
            List<Pass> Same = new List<Pass> { Pass };
            if ((Pass == null) || Pass.Finishing || (Pass.CutCells == null) || (Pass.CutCells.Count == 0))
            {
                return Same;
            }

            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Pieces = PiecesOf(Pass.CutCells);
            if (Pieces.Count <= 1)
            {
                return Same;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillScale = Grid.Compaction > 0.0 ? Grid.Compaction : 1.0;
            Double FillPer = CutPer * FillScale;
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Fills =
                ShareFill(Pass.FillCells, Pieces, CutPer, FillPer);
            List<Pass> Built = new List<Pass>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> HeldFill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            for (Int32 Index = 0; Index < Pieces.Count; Index += 1)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut = Pieces[Index];
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = Fills[Index];
                if ((Cut.Count == 0) && (Fill.Count == 0))
                {
                    continue;
                }

                if (Cut.Count == 0)
                {
                    // Spare fill stays with a haul. It is not a second cut.
                    HeldFill.AddRange(Fill);
                    continue;
                }

                if (HeldFill.Count > 0)
                {
                    HeldFill.AddRange(Fill);
                    Fill = HeldFill;
                    HeldFill = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                }

                if (Fill.Count == 0)
                {
                    // The bowl still has this cut. Balance adds the spread afterwards.
                    Built.Add(RebuildCutOnly(Pass, Cut, Grid, CutPer));
                    continue;
                }

                Built.Add(Rebuild(Pass, Cut, Fill, Grid, CutPer));
            }

            if (HeldFill.Count > 0)
            {
                if (Built.Count == 0)
                {
                    return Same;
                }

                Pass Host = Built[Built.Count - 1];
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> HostFill =
                    new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Host.FillCells);
                HostFill.AddRange(HeldFill);
                Built[Built.Count - 1] = Rebuild(Pass, Host.CutCells, HostFill, Grid, CutPer);
            }

            if (Built.Count == 0)
            {
                return Same;
            }

            return Built;
        }

        /// <summary>
        /// Builds a haul for one piece and keeps the parent haul's labels.
        /// </summary>
        /// <param name="Source">Haul the piece was taken from.</param>
        /// <param name="Cut">Cut cells of the piece.</param>
        /// <param name="Fill">Fill cells assigned to the piece.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut depth.</param>
        /// <returns>The piece as its own haul.</returns>
        private static Pass Rebuild
            (
            Pass Source,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Grid Grid,
            Double CutPer
            )
        {
            Double LoadBcy = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cut)
            {
                LoadBcy += Entry.DepthM * CutPer;
            }

            // The cells are already in drive order. BuildPass must not hop them.
            Pass Built = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                LoadBcy,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Built.Stage = Source.Stage;
            Built.RibbonOrder = Source.RibbonOrder;
            Built.StackedLifts = Source.StackedLifts;
            Built.Finishing = false;
            Built.SoilSource = Source.SoilSource;
            Built.LastTouchedRoute = Source.LastTouchedRoute;
            Built.CutHeadingDeg = Source.CutHeadingDeg;
            Built.FillHeadingDeg = Source.FillHeadingDeg;
            return Built;
        }

        /// <summary>
        /// Builds a haul that has cut and no spread yet. The balance step places the spread.
        /// </summary>
        /// <param name="Source">Haul the piece was taken from.</param>
        /// <param name="Cut">Cut cells of the piece.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut depth.</param>
        /// <returns>The piece as its own haul.</returns>
        private static Pass RebuildCutOnly
            (
            Pass Source,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            Grid Grid,
            Double CutPer
            )
        {
            Double LoadBcy = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cut)
            {
                LoadBcy += Entry.DepthM * CutPer;
            }

            (Double X, Double Y) Start = Grid.CellCenterXy(Cut[0].Cell.Bx, Cut[0].Cell.By);
            (Double X, Double Y) End = Grid.CellCenterXy(Cut[Cut.Count - 1].Cell.Bx, Cut[Cut.Count - 1].Cell.By);
            Pass Built = new Pass(
                Cut,
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                LoadBcy,
                0.0,
                Start,
                End,
                End,
                End);
            Built.Stage = Source.Stage;
            Built.RibbonOrder = Source.RibbonOrder;
            Built.StackedLifts = Source.StackedLifts;
            Built.Finishing = false;
            Built.SoilSource = Source.SoilSource;
            Built.LastTouchedRoute = Source.LastTouchedRoute;
            Built.CutHeadingDeg = Source.CutHeadingDeg;
            Built.FillHeadingDeg = Source.FillHeadingDeg;
            return Built;
        }

        /// <summary>
        /// Gives each cut piece a share of the fill whose placed volume matches that piece's cut.
        /// The walk follows the fill's existing order, so each share stays one dump sequence.
        /// </summary>
        /// <param name="Fill">Fill cells of the original haul.</param>
        /// <param name="Pieces">Cut pieces, in drive order.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut depth.</param>
        /// <param name="FillPer">Bank cubic yards per metre of fill depth, including shrink.</param>
        /// <returns>One fill list per cut piece.</returns>
        private static List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> ShareFill
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Pieces,
            Double CutPer,
            Double FillPer
            )
        {
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Shares =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            Double[] Target = new Double[Pieces.Count];
            Double[] Have = new Double[Pieces.Count];
            for (Int32 Index = 0; Index < Pieces.Count; Index += 1)
            {
                Shares.Add(new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>());
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pieces[Index])
                {
                    Target[Index] += Entry.DepthM * CutPer;
                }
            }

            Int32 Piece = 0;
            if (Fill != null)
            {
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Fill)
                {
                    Double Left = Entry.DepthM;
                    while ((Left > DEPTH_EPSILON_M) && (Piece < Pieces.Count))
                    {
                        Double NeedBcy = Target[Piece] - Have[Piece];
                        if (NeedBcy <= 1e-6)
                        {
                            Piece += 1;
                            continue;
                        }

                        Double NeedDepth = NeedBcy / FillPer;
                        Double Take = Left < NeedDepth ? Left : NeedDepth;
                        Shares[Piece].Add((Entry.Cell, Take));
                        Have[Piece] += Take * FillPer;
                        Left -= Take;
                    }

                    // The last piece keeps any depth the targets did not claim.
                    if ((Left > DEPTH_EPSILON_M) && (Shares.Count > 0))
                    {
                        Int32 Last = Shares.Count - 1;
                        Shares[Last].Add((Entry.Cell, Left));
                    }
                }
            }

            return Shares;
        }

        /// <summary>
        /// Groups cells that share a side or a corner. Order inside a piece follows the list.
        /// A jump in the list is still one piece when the cells touch, because the blade
        /// can step across the corner. A cell that touches two pieces joins them.
        /// </summary>
        /// <param name="Cells">Cells. Repeated cells stay on the same piece.</param>
        /// <returns>The pieces, in the order their first cell appeared.</returns>
        private static List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> PiecesOf
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Pieces =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            if ((Cells == null) || (Cells.Count == 0))
            {
                return Pieces;
            }

            Dictionary<(Int32 Bx, Int32 By), Int32> Owner =
                new Dictionary<(Int32 Bx, Int32 By), Int32>();
            (Int32 Dx, Int32 Dy)[] Touch =
            {
                (1, 0), (-1, 0), (0, 1), (0, -1),
                (1, 1), (1, -1), (-1, 1), (-1, -1),
            };
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Owner.TryGetValue(Entry.Cell, out Int32 Existing))
                {
                    Pieces[Existing].Add(Entry);
                    continue;
                }

                Int32 Found = -1;
                for (Int32 Step = 0; Step < Touch.Length; Step += 1)
                {
                    (Int32 Bx, Int32 By) Neighbor = (
                        Entry.Cell.Bx + Touch[Step].Dx,
                        Entry.Cell.By + Touch[Step].Dy);
                    if (Owner.TryGetValue(Neighbor, out Int32 NeighborPiece))
                    {
                        Found = NeighborPiece;
                        break;
                    }
                }

                if (Found < 0)
                {
                    Found = Pieces.Count;
                    Pieces.Add(new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>());
                }

                // A cell that touches two pieces joins them. The blade already connects them.
                for (Int32 Step = 0; Step < Touch.Length; Step += 1)
                {
                    (Int32 Bx, Int32 By) Neighbor = (
                        Entry.Cell.Bx + Touch[Step].Dx,
                        Entry.Cell.By + Touch[Step].Dy);
                    if (!Owner.TryGetValue(Neighbor, out Int32 Other) || (Other == Found))
                    {
                        continue;
                    }

                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Moved in Pieces[Other])
                    {
                        Owner[Moved.Cell] = Found;
                    }

                    Pieces[Found].AddRange(Pieces[Other]);
                    Pieces[Other] = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                }

                Owner[Entry.Cell] = Found;
                Pieces[Found].Add(Entry);
            }

            Pieces.RemoveAll(Piece => Piece.Count == 0);
            return Pieces;
        }
    }
}

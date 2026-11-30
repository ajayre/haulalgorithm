using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Builds one flow load as a continuous lane. Parked: the ribbon is the
    /// default. Pairing regions by the distance between their centres sent the
    /// empty return about 19.5 km on Shop Test Area C, against about 5.2 km
    /// for the ribbon. The lane follows the region's long axis or the direction
    /// toward that fill, whichever fills the first lane more.
    /// </summary>
    internal static class StripFlowSearch
    {
        /// <summary>
        /// Depth that is still soil, in metres.
        /// </summary>
        private const Double DEPTH_EPSILON_M = 1e-4;

        /// <summary>
        /// Volume small enough that the bowl is full, in bank cubic yards.
        /// </summary>
        private const Double VOLUME_FLOOR_BCY = 1e-4;

        /// <summary>
        /// A step longer than this, in cell widths, ends a continuous lane.
        /// </summary>
        private const Double LANE_BREAK_CELLS = 1.5;

        /// <summary>
        /// One connected region of remaining cut or fill.
        /// </summary>
        private sealed class Region
        {
            /// <summary>
            /// Initializes a region from its cells.
            /// </summary>
            /// <param name="Cells">Cells that touch by a side.</param>
            public Region
                (
                List<(Int32 Bx, Int32 By)> Cells
                )
            {
                this.Cells = Cells;
                Double East = 0.0;
                Double North = 0.0;
                foreach ((Int32 Bx, Int32 By) Cell in Cells)
                {
                    East += Cell.Bx + 0.5;
                    North += Cell.By + 0.5;
                }

                Double Count = Math.Max(1, Cells.Count);
                Centroid = (East / Count, North / Count);
            }

            /// <summary>Gets the cells.</summary>
            public List<(Int32 Bx, Int32 By)> Cells { get; }

            /// <summary>Gets the centre of the cells, in cell coordinates.</summary>
            public (Double X, Double Y) Centroid { get; }
        }

        /// <summary>
        /// Takes the next strip load and removes it from the remaining depth.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Ledger">Volume conversion. Depth arrays are not written.</param>
        /// <param name="CutLeft">Cut depth still to take. This load is subtracted.</param>
        /// <param name="FillLeft">Fill depth still to place. This load is subtracted.</param>
        /// <param name="MaximumLoadBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="BladeWidthM">Blade width in metres. Unused by the lane bin; the bin is one cell.</param>
        /// <param name="MaxDepthM">Deepest one pass may take from one cell, in metres.</param>
        /// <param name="CapM">Most blade-up one haul may drive, in metres. Zero or less does not limit the haul.</param>
        /// <returns>The load, or null when no cut or fill remains.</returns>
        internal static Pass TryNext
            (
            Grid Grid,
            HaulWorkLedger Ledger,
            Double[,] CutLeft,
            Double[,] FillLeft,
            Double MaximumLoadBcy,
            Double BladeWidthM,
            Double MaxDepthM,
            Double CapM
            )
        {
            if ((Grid == null) || (Ledger == null) || (CutLeft == null) || (FillLeft == null))
            {
                return null;
            }

            if ((MaximumLoadBcy <= 0.0) || (MaxDepthM <= 0.0) || Double.IsNaN(BladeWidthM))
            {
                return null;
            }

            List<Region> Cuts = Components(CutLeft, Grid);
            List<Region> Fills = Components(FillLeft, Grid);
            if ((Cuts.Count == 0) || (Fills.Count == 0))
            {
                return null;
            }

            // The fullest region goes first. A thin scrap waits until the thick regions are gone.
            Cuts.Sort((Left, Right) => Right.Cells.Count.CompareTo(Left.Cells.Count));
            Double CutPer = Ledger.CutBcyPerDepthM;
            Double FillPer = Ledger.FillBcyPerDepthM;
            if ((CutPer <= 0.0) || (FillPer <= 0.0))
            {
                return null;
            }

            foreach (Region Cut in Cuts)
            {
                Region Fill = Nearest(Cut, Fills);
                if (Fill == null)
                {
                    continue;
                }

                (Double X, Double Y) LongAxis = LongAxisOf(Cut);
                (Double X, Double Y) TowardFill = Unit(
                    Fill.Centroid.X - Cut.Centroid.X,
                    Fill.Centroid.Y - Cut.Centroid.Y,
                    LongAxis);
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> AlongLong =
                    TakeLanes(Cut, LongAxis, CutLeft, Grid, MaximumLoadBcy, MaxDepthM, CapM, CutPer, Commit: false);
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> AlongFill =
                    TakeLanes(Cut, TowardFill, CutLeft, Grid, MaximumLoadBcy, MaxDepthM, CapM, CutPer, Commit: false);
                // The direction that fills more of the first visit wins. A tie hauls toward the fill.
                Boolean UseFill = Volume(AlongFill, CutPer) >= Volume(AlongLong, CutPer);
                (Double X, Double Y) Axis = UseFill ? TowardFill : LongAxis;
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Taken =
                    TakeLanes(Cut, Axis, CutLeft, Grid, MaximumLoadBcy, MaxDepthM, CapM, CutPer, Commit: true);
                if (Taken.Count == 0)
                {
                    continue;
                }

                Double CutBcy = Volume(Taken, CutPer);
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Placed =
                    PlaceStrip(Fill, Fills, FillLeft, Grid, CutBcy, MaxDepthM, FillPer);
                Double SpreadBcy = Volume(Placed, FillPer);
                // The fill could not hold the lane. Give the extra cut back so the bowl matches.
                if (SpreadBcy + 1e-6 < CutBcy)
                {
                    CutBcy = ShrinkCut(Taken, CutLeft, CutBcy - SpreadBcy, CutPer);
                }

                if ((Taken.Count == 0) || (Placed.Count == 0) || (CutBcy <= DEPTH_EPSILON_M))
                {
                    Refund(Taken, CutLeft);
                    Refund(Placed, FillLeft);
                    continue;
                }

                (Int32 Bx, Int32 By) CutStart = Taken[0].Cell;
                (Int32 Bx, Int32 By) CutEnd = Taken[Taken.Count - 1].Cell;
                (Int32 Bx, Int32 By) FillStart = Placed[0].Cell;
                (Int32 Bx, Int32 By) FillEnd = Placed[Placed.Count - 1].Cell;
                (Double X, Double Y) CutStartXy = Grid.CellCenterXy(CutStart.Bx, CutStart.By);
                (Double X, Double Y) CutEndXy = Grid.CellCenterXy(CutEnd.Bx, CutEnd.By);
                (Double X, Double Y) FillStartXy = Grid.CellCenterXy(FillStart.Bx, FillStart.By);
                (Double X, Double Y) FillEndXy = Grid.CellCenterXy(FillEnd.Bx, FillEnd.By);
                Double HaulM = Distance(CutEndXy, FillStartXy);
                Pass Pass = new Pass(
                    Taken,
                    Placed,
                    CutBcy,
                    HaulM,
                    CutStartXy,
                    CutEndXy,
                    FillStartXy,
                    FillEndXy);
                // The cell list is the lane. Guidance must follow it and not sweep a new heading.
                Pass.RibbonOrder = true;
                Pass.CutHeadingDeg = Heading(Axis);
                Pass.FillHeadingDeg = Heading(Axis);
                return Pass;
            }

            return null;
        }

        /// <summary>
        /// Walks adjacent lanes of one region until the bowl is full or the cap is spent.
        /// </summary>
        /// <param name="Region">Cut region.</param>
        /// <param name="Axis">Lane direction, as a unit vector in cell coordinates.</param>
        /// <param name="CutLeft">Remaining cut. Written only when <paramref name="Commit"/> is true.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="MaximumLoadBcy">Bowl capacity.</param>
        /// <param name="MaxDepthM">Depth limit per cell.</param>
        /// <param name="CapM">Blade-up cap. Zero or less does not stop the haul.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut.</param>
        /// <param name="Commit">True subtracts the taken depth.</param>
        /// <returns>Cells in drive order.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> TakeLanes
            (
            Region Region,
            (Double X, Double Y) Axis,
            Double[,] CutLeft,
            Grid Grid,
            Double MaximumLoadBcy,
            Double MaxDepthM,
            Double CapM,
            Double CutPer,
            Boolean Commit
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Taken =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            (Double X, Double Y) Side = (-Axis.Y, Axis.X);
            Dictionary<Int32, List<(Int32 Bx, Int32 By)>> Lanes =
                new Dictionary<Int32, List<(Int32 Bx, Int32 By)>>();
            foreach ((Int32 Bx, Int32 By) Cell in Region.Cells)
            {
                if (!GradeWork.IsScraperWork(Cell.By, Cell.Bx, CutLeft[Cell.By, Cell.Bx]))
                {
                    continue;
                }

                // Across is in cells. One bin is one cell of the lane, not one metre.
                Double Across = ((Cell.Bx + 0.5) * Side.X) + ((Cell.By + 0.5) * Side.Y);
                Int32 Bin = (Int32)Math.Round(Across, MidpointRounding.AwayFromZero);
                if (!Lanes.TryGetValue(Bin, out List<(Int32 Bx, Int32 By)> Lane))
                {
                    Lane = new List<(Int32 Bx, Int32 By)>();
                    Lanes[Bin] = Lane;
                }

                Lane.Add(Cell);
            }

            if (Lanes.Count == 0)
            {
                return Taken;
            }

            List<Int32> Bins = new List<Int32>(Lanes.Keys);
            Bins.Sort();
            Double LeftBcy = MaximumLoadBcy;
            Double UsedM = 0.0;
            Boolean HasEnd = false;
            (Double X, Double Y) Previous = (0.0, 0.0);
            Boolean Forward = true;
            foreach (Int32 Bin in Bins)
            {
                List<(Int32 Bx, Int32 By)> Lane = Lanes[Bin];
                Lane.Sort((Left, Right) =>
                {
                    Double LeftAlong = ((Left.Bx + 0.5) * Axis.X) + ((Left.By + 0.5) * Axis.Y);
                    Double RightAlong = ((Right.Bx + 0.5) * Axis.X) + ((Right.By + 0.5) * Axis.Y);
                    return LeftAlong.CompareTo(RightAlong);
                });
                if (!Forward)
                {
                    Lane.Reverse();
                }

                Forward = !Forward;
                foreach ((Int32 Bx, Int32 By) Cell in Lane)
                {
                    (Double X, Double Y) Here = Grid.CellCenterXy(Cell.Bx, Cell.By);
                    if (HasEnd)
                    {
                        Double GapM = Distance(Previous, Here);
                        Double StepCells = GapM / Grid.GridSizeM;
                        // A neighbour in the lane is still blade-down. A real hop lifts the blade.
                        if (StepCells > LANE_BREAK_CELLS)
                        {
                            if ((CapM > 0.0) && ((UsedM + GapM) > CapM))
                            {
                                return Taken;
                            }

                            UsedM += GapM;
                        }
                    }

                    Double RoomM = LeftBcy / CutPer;
                    Double DepthM = CutLeft[Cell.By, Cell.Bx];
                    if (DepthM > MaxDepthM)
                    {
                        DepthM = MaxDepthM;
                    }

                    if (DepthM > RoomM)
                    {
                        DepthM = RoomM;
                    }

                    // A cell inside the grade tolerance is done. It does not continue the cut.
                    if (!GradeWork.IsScraperWork(Cell.By, Cell.Bx, CutLeft[Cell.By, Cell.Bx]))
                    {
                        continue;
                    }

                    if (DepthM <= DEPTH_EPSILON_M)
                    {
                        Previous = Here;
                        HasEnd = true;
                        if (LeftBcy <= VOLUME_FLOOR_BCY)
                        {
                            return Taken;
                        }

                        continue;
                    }

                    Taken.Add((Cell, DepthM));
                    LeftBcy -= DepthM * CutPer;
                    if (Commit)
                    {
                        CutLeft[Cell.By, Cell.Bx] -= DepthM;
                        if (CutLeft[Cell.By, Cell.Bx] < 0.0)
                        {
                            CutLeft[Cell.By, Cell.Bx] = 0.0;
                        }

                        // The sliver left inside the tolerance is land-plane work, not the next hit.
                        if (!GradeWork.IsScraperWork(Cell.By, Cell.Bx, CutLeft[Cell.By, Cell.Bx]))
                        {
                            CutLeft[Cell.By, Cell.Bx] = 0.0;
                        }
                    }

                    Previous = Here;
                    HasEnd = true;
                    if (LeftBcy <= VOLUME_FLOOR_BCY)
                    {
                        return Taken;
                    }
                }
            }

            return Taken;
        }

        /// <summary>
        /// Places the load as one strip on the fill region, then the next region if that strip is short.
        /// </summary>
        /// <param name="First">Fill region paired with the cut.</param>
        /// <param name="Fills">Every remaining fill region, nearest first after <paramref name="First"/>.</param>
        /// <param name="FillLeft">Remaining fill. The placed depth is subtracted.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="NeedBcy">Bank volume to place.</param>
        /// <param name="MaxDepthM">Depth limit per cell.</param>
        /// <param name="FillPer">Bank cubic yards per metre of fill.</param>
        /// <returns>Fill cells in drive order.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PlaceStrip
            (
            Region First,
            List<Region> Fills,
            Double[,] FillLeft,
            Grid Grid,
            Double NeedBcy,
            Double MaxDepthM,
            Double FillPer
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Placed =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<Region> Order = new List<Region> { First };
            List<Region> Rest = new List<Region>(Fills);
            Rest.Sort((Left, Right) =>
            {
                Double LeftDistance = Distance(First.Centroid, Left.Centroid);
                Double RightDistance = Distance(First.Centroid, Right.Centroid);
                return LeftDistance.CompareTo(RightDistance);
            });
            foreach (Region Region in Rest)
            {
                if (!Object.ReferenceEquals(Region, First))
                {
                    Order.Add(Region);
                }
            }

            Double LeftBcy = NeedBcy;
            foreach (Region Region in Order)
            {
                if (LeftBcy <= VOLUME_FLOOR_BCY)
                {
                    break;
                }

                (Double X, Double Y) Axis = LongAxisOf(Region);
                // One continuous strip. The cap is a loading rule; the dump keeps going on the next lane.
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Lane = TakeLanes(
                    Region,
                    Axis,
                    FillLeft,
                    Grid,
                    LeftBcy,
                    MaxDepthM,
                    CapM: 0.0,
                    FillPer,
                    Commit: true);
                Placed.AddRange(Lane);
                LeftBcy -= Volume(Lane, FillPer);
            }

            return Placed;
        }

        /// <summary>
        /// Gives cut back from the tail until the load matches the spread.
        /// </summary>
        /// <param name="Taken">Cut cells. The tail is shortened in place.</param>
        /// <param name="CutLeft">Cut ledger the returned depth is added to.</param>
        /// <param name="ExtraBcy">Volume to give back.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut.</param>
        /// <returns>The volume still on the haul.</returns>
        private static Double ShrinkCut
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Taken,
            Double[,] CutLeft,
            Double ExtraBcy,
            Double CutPer
            )
        {
            Double Left = ExtraBcy;
            for (Int32 Index = Taken.Count - 1; (Index >= 0) && (Left > VOLUME_FLOOR_BCY); Index -= 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Taken[Index];
                Double HaveBcy = Entry.DepthM * CutPer;
                if (HaveBcy <= Left + VOLUME_FLOOR_BCY)
                {
                    CutLeft[Entry.Cell.By, Entry.Cell.Bx] += Entry.DepthM;
                    Left -= HaveBcy;
                    Taken.RemoveAt(Index);
                    continue;
                }

                Double ReturnM = Left / CutPer;
                CutLeft[Entry.Cell.By, Entry.Cell.Bx] += ReturnM;
                Taken[Index] = (Entry.Cell, Entry.DepthM - ReturnM);
                Left = 0.0;
            }

            return Volume(Taken, CutPer);
        }

        /// <summary>
        /// Puts a cell list back onto a depth ledger.
        /// </summary>
        /// <param name="Cells">Cells to return.</param>
        /// <param name="Ledger">Depth array.</param>
        private static void Refund
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double[,] Ledger
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Ledger[Entry.Cell.By, Entry.Cell.Bx] += Entry.DepthM;
            }

            Cells.Clear();
        }

        /// <summary>
        /// Groups remaining depth into side-connected regions.
        /// </summary>
        /// <param name="Depth">Depth array. Empty cells are skipped.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The regions, in scan order.</returns>
        private static List<Region> Components
            (
            Double[,] Depth,
            Grid Grid
            )
        {
            Boolean[,] Seen = new Boolean[Grid.Height, Grid.Width];
            List<Region> Found = new List<Region>();
            (Int32 Dx, Int32 Dy)[] Sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (Seen[By, Bx] || !Grid.Valid[By, Bx] || !GradeWork.IsScraperWork(By, Bx, Depth[By, Bx]))
                    {
                        continue;
                    }

                    List<(Int32 Bx, Int32 By)> Cells = new List<(Int32 Bx, Int32 By)>();
                    Stack<(Int32 Bx, Int32 By)> Pending = new Stack<(Int32 Bx, Int32 By)>();
                    Pending.Push((Bx, By));
                    Seen[By, Bx] = true;
                    while (Pending.Count > 0)
                    {
                        (Int32 Bx, Int32 By) Cell = Pending.Pop();
                        Cells.Add(Cell);
                        foreach ((Int32 Dx, Int32 Dy) Step in Sides)
                        {
                            Int32 Nx = Cell.Bx + Step.Dx;
                            Int32 Ny = Cell.By + Step.Dy;
                            if ((Nx < 0) || (Ny < 0) || (Nx >= Grid.Width) || (Ny >= Grid.Height))
                            {
                                continue;
                            }

                            if (Seen[Ny, Nx] || !Grid.Valid[Ny, Nx] || !GradeWork.IsScraperWork(Ny, Nx, Depth[Ny, Nx]))
                            {
                                continue;
                            }

                            Seen[Ny, Nx] = true;
                            Pending.Push((Nx, Ny));
                        }
                    }

                    Found.Add(new Region(Cells));
                }
            }

            return Found;
        }

        /// <summary>
        /// The fill region whose centre is nearest the cut.
        /// </summary>
        /// <param name="Cut">Cut region.</param>
        /// <param name="Fills">Fill regions.</param>
        /// <returns>The nearest fill, or null when there is none.</returns>
        private static Region Nearest
            (
            Region Cut,
            List<Region> Fills
            )
        {
            Region Best = null;
            Double BestDistance = Double.MaxValue;
            foreach (Region Fill in Fills)
            {
                Double Gap = Distance(Cut.Centroid, Fill.Centroid);
                if (Gap < BestDistance)
                {
                    Best = Fill;
                    BestDistance = Gap;
                }
            }

            return Best;
        }

        /// <summary>
        /// The long axis of a region, from the spread of its cell centres.
        /// </summary>
        /// <param name="Region">The region.</param>
        /// <returns>A unit vector in cell coordinates.</returns>
        private static (Double X, Double Y) LongAxisOf
            (
            Region Region
            )
        {
            Double MeanX = Region.Centroid.X;
            Double MeanY = Region.Centroid.Y;
            Double Cxx = 0.0;
            Double Cyy = 0.0;
            Double Cxy = 0.0;
            foreach ((Int32 Bx, Int32 By) Cell in Region.Cells)
            {
                Double Dx = (Cell.Bx + 0.5) - MeanX;
                Double Dy = (Cell.By + 0.5) - MeanY;
                Cxx += Dx * Dx;
                Cyy += Dy * Dy;
                Cxy += Dx * Dy;
            }

            // One cell has no axis. East keeps the lane defined.
            if ((Cxx + Cyy) <= DEPTH_EPSILON_M)
            {
                return (1.0, 0.0);
            }

            Double Angle = 0.5 * Math.Atan2(2.0 * Cxy, Cxx - Cyy);
            return (Math.Cos(Angle), Math.Sin(Angle));
        }

        /// <summary>
        /// A unit vector. A zero step uses the fallback.
        /// </summary>
        /// <param name="X">East component.</param>
        /// <param name="Y">North component.</param>
        /// <param name="Fallback">Vector used when the step has no length.</param>
        /// <returns>The unit vector.</returns>
        private static (Double X, Double Y) Unit
            (
            Double X,
            Double Y,
            (Double X, Double Y) Fallback
            )
        {
            Double Length = Math.Sqrt((X * X) + (Y * Y));
            if (Length <= DEPTH_EPSILON_M)
            {
                return Fallback;
            }

            return (X / Length, Y / Length);
        }

        /// <summary>
        /// Compass heading of a unit vector, in degrees.
        /// </summary>
        /// <param name="Axis">Direction.</param>
        /// <returns>The heading.</returns>
        private static Double Heading
            (
            (Double X, Double Y) Axis
            )
        {
            Double Degrees = Math.Atan2(Axis.X, Axis.Y) * (180.0 / Math.PI);
            if (Degrees < 0.0)
            {
                Degrees += 360.0;
            }

            return Degrees;
        }

        /// <summary>
        /// Bank volume of a cell list.
        /// </summary>
        /// <param name="Cells">Cells and depths.</param>
        /// <param name="PerDepth">Bank cubic yards per metre of depth.</param>
        /// <returns>The volume.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double PerDepth
            )
        {
            Double Sum = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Sum += Entry.DepthM * PerDepth;
            }

            return Sum;
        }

        /// <summary>
        /// Straight distance in the same units as the two points.
        /// </summary>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <returns>The distance.</returns>
        private static Double Distance
            (
            (Double X, Double Y) From,
            (Double X, Double Y) To
            )
        {
            Double Dx = To.X - From.X;
            Double Dy = To.Y - From.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

    }
}

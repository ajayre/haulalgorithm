using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Covers leftover cells with a few long straight passes. Each pass is one
    /// blade-at-target line at least two turning radii long, aimed along the
    /// approach heading, then along the cross heading. Lines are ordered as a
    /// serpentine. A cell that cannot sit on such a line is handed to finishing.
    /// </summary>
    internal static class CleanupSweeps
    {
        /// <summary>Depth that is not work.</summary>
        private const Double DEPTH_EPSILON_M = 1e-4;

        /// <summary>
        /// Each end of a coverage run is extended by this fraction of a cell.
        /// Matches <c>CoveragePlanner</c> so the length agrees with the blade-down run.
        /// </summary>
        private const Double ENDPOINT_EXTENSION = 0.98;

        /// <summary>The passes that were built, and the cells that were not.</summary>
        internal sealed class Outcome
        {
            /// <summary>Initializes an empty outcome.</summary>
            public Outcome()
            {
                Passes = new List<Pass>();
                Finishing = new List<FinishingCell>();
            }

            /// <summary>Gets the sweep passes, in serpentine order.</summary>
            public List<Pass> Passes { get; }

            /// <summary>Gets cells that could not join a long enough line.</summary>
            public List<FinishingCell> Finishing { get; }
        }

        /// <summary>One straight line of cells, pads included.</summary>
        private sealed class Line
        {
            /// <summary>Cells in drive order. Pads have no depth.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells;

            /// <summary>Cross-track position, used to order the serpentine.</summary>
            public Double Cross;

            /// <summary>Direction of the line, degrees anticlockwise from east.</summary>
            public Double HeadingDeg;
        }

        /// <summary>
        /// Heading of the longest bulk cut, in degrees anticlockwise from east.
        /// Zero when no cut run has a direction.
        /// </summary>
        /// <param name="Passes">Trips already on the plan.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Approach heading in degrees.</returns>
        internal static Double ApproachHeadingDeg
            (
            IReadOnlyList<Pass> Passes,
            Grid Grid
            )
        {
            Double BestLength = 0.0;
            Double Best = 0.0;
            if (Passes == null)
            {
                return Best;
            }

            foreach (Pass Pass in Passes)
            {
                if ((Pass == null) || (Pass.CutCells == null) || (Pass.CutCells.Count < 2))
                {
                    continue;
                }

                (Double X, Double Y) Start = Grid.CellCenterXy(
                    Pass.CutCells[0].Cell.Bx,
                    Pass.CutCells[0].Cell.By);
                (Int32 Bx, Int32 By) Last = Pass.CutCells[Pass.CutCells.Count - 1].Cell;
                (Double X, Double Y) End = Grid.CellCenterXy(Last.Bx, Last.By);
                Double Dx = End.X - Start.X;
                Double Dy = End.Y - Start.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length > BestLength)
                {
                    BestLength = Length;
                    Best = Math.Atan2(Dy, Dx) * 180.0 / Math.PI;
                }
            }

            return Best;
        }

        /// <summary>
        /// Builds at most <paramref name="MaxSweeps"/> serpentine sweeps.
        /// The first sweep uses the approach heading. The next uses the cross heading.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cut">Leftover cut.</param>
        /// <param name="Fill">Leftover fill.</param>
        /// <param name="ApproachHeadingDeg">Direction of the first sweep, degrees from east. NaN uses the cells' long axis.</param>
        /// <param name="RadiusM">Minimum turning radius in metres. A line must be at least twice this.</param>
        /// <param name="LaneWidthM">One blade lane, in metres.</param>
        /// <param name="MaxSweeps">How many headings may be tried. Zero sends every cell to finishing.</param>
        /// <param name="BowlBcy">Bowl capacity. A line is shaved down to it.</param>
        /// <returns>The passes and the finishing cells.</returns>
        internal static Outcome Build
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Double ApproachHeadingDeg,
            Double RadiusM,
            Double LaneWidthM,
            Int32 MaxSweeps,
            Double BowlBcy
            )
        {
            Outcome Result = new Outcome();
            if (Grid == null)
            {
                return Result;
            }

            Dictionary<(Int32 Bx, Int32 By), Double> CutLeft = Sum(Cut);
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft = Sum(Fill);
            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            Double Heading = ApproachHeadingDeg;
            if (!Double.IsFinite(Heading))
            {
                Heading = MajorAxisDeg(Grid, CutLeft, FillLeft);
            }

            Double MinimumM = Math.Max(0.0, 2.0 * RadiusM);
            Int32 Sweeps = Math.Max(0, MaxSweeps);
            for (Int32 Sweep = 0; Sweep < Sweeps; Sweep += 1)
            {
                if ((CutLeft.Count == 0) && (FillLeft.Count == 0))
                {
                    break;
                }

                // The first heading is the leftover trip. A further heading is
                // an extra sweep, kept only when it still lowers the objective.
                // A zero penalty keeps today's second sweep.
                if ((Sweep > 0) && !PlanObjective.ExtraSweepLinePays(Grid))
                {
                    break;
                }

                Double SweepHeading = Heading + (Sweep * 90.0);
                List<Line> CutLines = BuildLines(
                    Grid, CutLeft, FillLeft, SweepHeading, LaneWidthM, MinimumM);
                List<Line> FillLines = BuildLines(
                    Grid, FillLeft, CutLeft, SweepHeading, LaneWidthM, MinimumM);
                // Cells on a line that never pairs stay loose for the other heading.
                Pair(Grid, Result.Passes, CutLines, FillLines, CutLeft, FillLeft, CutPer, FillPer, BowlBcy);
            }

            Hand(Result.Finishing, CutLeft, HaulLaneBuilder.WorkKind.Cut, CutPer);
            Hand(Result.Finishing, FillLeft, HaulLaneBuilder.WorkKind.Fill, FillPer);
            return Result;
        }

        /// <summary>
        /// Groups one side into straight lines that already meet the minimum length.
        /// Cells on a short piece stay in the pool.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Work">Depth still loose on this side. Cells placed on a line are removed.</param>
        /// <param name="Other">The other side. A line does not pave through it.</param>
        /// <param name="HeadingDeg">Line direction, degrees from east.</param>
        /// <param name="LaneWidthM">Bin width.</param>
        /// <param name="MinimumM">Blade-down length a line must reach.</param>
        /// <returns>Lines in serpentine order.</returns>
        private static List<Line> BuildLines
            (
            Grid Grid,
            Dictionary<(Int32 Bx, Int32 By), Double> Work,
            Dictionary<(Int32 Bx, Int32 By), Double> Other,
            Double HeadingDeg,
            Double LaneWidthM,
            Double MinimumM
            )
        {
            List<Line> Lines = new List<Line>();
            if ((Work.Count == 0) || !(LaneWidthM > 0.0))
            {
                return Lines;
            }

            Double Radians = HeadingDeg * Math.PI / 180.0;
            Double Ux = Math.Cos(Radians);
            Double Uy = Math.Sin(Radians);
            Dictionary<Int64, List<(Int32 Bx, Int32 By)>> Bins =
                new Dictionary<Int64, List<(Int32 Bx, Int32 By)>>();
            foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Work)
            {
                // A cell inside the grade tolerance is a miss. The land plane takes it later.
                if (SmallLoadRules.IsActive)
                {
                    if (!GradeWork.IsScraperWork(Entry.Key.By, Entry.Key.Bx, Entry.Value))
                    {
                        continue;
                    }
                }
                else if (!(Entry.Value > DEPTH_EPSILON_M))
                {
                    continue;
                }

                (Double X, Double Y) At = Grid.CellCenterXy(Entry.Key.Bx, Entry.Key.By);
                Double Cross = (At.X * -Uy) + (At.Y * Ux);
                Int64 Bin = (Int64)Math.Round(Cross / LaneWidthM);
                if (!Bins.TryGetValue(Bin, out List<(Int32 Bx, Int32 By)> Cells))
                {
                    Cells = new List<(Int32 Bx, Int32 By)>();
                    Bins[Bin] = Cells;
                }

                Cells.Add(Entry.Key);
            }

            List<Int64> Keys = new List<Int64>(Bins.Keys);
            Keys.Sort();
            Boolean Flip = false;
            foreach (Int64 Key in Keys)
            {
                List<(Int32 Bx, Int32 By)> Cells = Bins[Key];
                Cells.RemoveAll(Cell => !Work.ContainsKey(Cell));
                if (Cells.Count == 0)
                {
                    continue;
                }

                Cells.Sort((Left, Right) =>
                {
                    (Double X, Double Y) A = Grid.CellCenterXy(Left.Bx, Left.By);
                    (Double X, Double Y) B = Grid.CellCenterXy(Right.Bx, Right.By);
                    Double AlongA = (A.X * Ux) + (A.Y * Uy);
                    Double AlongB = (B.X * Ux) + (B.Y * Uy);
                    return AlongA.CompareTo(AlongB);
                });
                List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Pieces =
                    TracePieces(Grid, Cells, Work, Other, Ux, Uy, MinimumM);
                foreach (List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Piece in Pieces)
                {
                    if (!LongEnough(Grid, Piece, MinimumM) || !HasWork(Piece))
                    {
                        continue;
                    }

                    if (Flip)
                    {
                        Piece.Reverse();
                    }

                    (Double X, Double Y) Mid = Grid.CellCenterXy(Piece[0].Cell.Bx, Piece[0].Cell.By);
                    Lines.Add(new Line
                    {
                        Cells = Piece,
                        Cross = (Mid.X * -Uy) + (Mid.Y * Ux),
                        HeadingDeg = Flip ? HeadingDeg + 180.0 : HeadingDeg,
                    });
                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Piece)
                    {
                        if (Entry.DepthM > DEPTH_EPSILON_M)
                        {
                            Work.Remove(Entry.Cell);
                        }
                    }
                }

                Flip = !Flip;
            }

            return Lines;
        }

        /// <summary>
        /// Walks from the first work cell to the last, filling gaps with blade-at-target cells.
        /// An invalid cell or the other side's work splits the piece.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cells">Work cells on one lane, sorted along the heading.</param>
        /// <param name="Work">Depth of this side.</param>
        /// <param name="Other">Depth of the other side. Not paved through.</param>
        /// <param name="Ux">Along-track east.</param>
        /// <param name="Uy">Along-track north.</param>
        /// <param name="MinimumM">Blade-down length a piece is grown toward.</param>
        /// <returns>Contiguous pieces. Short ones are discarded by the caller.</returns>
        private static List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> TracePieces
            (
            Grid Grid,
            List<(Int32 Bx, Int32 By)> Cells,
            Dictionary<(Int32 Bx, Int32 By), Double> Work,
            Dictionary<(Int32 Bx, Int32 By), Double> Other,
            Double Ux,
            Double Uy,
            Double MinimumM
            )
        {
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Pieces =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            if (Cells.Count == 0)
            {
                return Pieces;
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Current =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            (Int32 Bx, Int32 By) Cursor = Cells[0];
            Work.TryGetValue(Cursor, out Double FirstDepth);
            Current.Add((Cursor, FirstDepth));
            for (Int32 Index = 1; Index < Cells.Count; Index += 1)
            {
                (Int32 Bx, Int32 By) Next = Cells[Index];
                Boolean Blocked = false;
                foreach ((Int32 Bx, Int32 By) Between in BetweenCells(Grid, Cursor, Next, Ux, Uy))
                {
                    if (Between == Next)
                    {
                        break;
                    }

                    if (!Inside(Grid, Between) || Blocks(Other, Between))
                    {
                        Blocked = true;
                        break;
                    }

                    if (!ContainsCell(Current, Between))
                    {
                        Double Depth = 0.0;
                        if (Work.TryGetValue(Between, out Double Have))
                        {
                            Depth = Have;
                        }

                        Current.Add((Between, Depth));
                    }
                }

                if (Blocked)
                {
                    if (Current.Count > 0)
                    {
                        Pieces.Add(Current);
                    }

                    Current = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                }

                Work.TryGetValue(Next, out Double DepthNext);
                Current.Add((Next, DepthNext));
                Cursor = Next;
            }

            if (Current.Count > 0)
            {
                Pieces.Add(Current);
            }

            foreach (List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Piece in Pieces)
            {
                ExtendToLength(Grid, Piece, Work, Other, Ux, Uy, MinimumM);
            }

            return Pieces;
        }

        /// <summary>
        /// Cells stepped from one work cell toward the next, one grid at a time.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="From">Start cell.</param>
        /// <param name="To">End cell.</param>
        /// <param name="Ux">Along-track east.</param>
        /// <param name="Uy">Along-track north.</param>
        /// <returns>Cells between the two, not including the start.</returns>
        private static List<(Int32 Bx, Int32 By)> BetweenCells
            (
            Grid Grid,
            (Int32 Bx, Int32 By) From,
            (Int32 Bx, Int32 By) To,
            Double Ux,
            Double Uy
            )
        {
            List<(Int32 Bx, Int32 By)> Stepped = new List<(Int32 Bx, Int32 By)>();
            (Double X, Double Y) At = Grid.CellCenterXy(From.Bx, From.By);
            (Double X, Double Y) End = Grid.CellCenterXy(To.Bx, To.By);
            Double Step = Math.Max(Grid.GridSizeM, 0.5);
            Double Remaining = Math.Sqrt(((End.X - At.X) * (End.X - At.X)) + ((End.Y - At.Y) * (End.Y - At.Y)));
            Int32 Guard = 0;
            (Int32 Bx, Int32 By) Previous = From;
            while ((Remaining > Step * 0.25) && (Guard < 64))
            {
                Guard += 1;
                At = (At.X + (Ux * Step), At.Y + (Uy * Step));
                Remaining = Math.Sqrt(((End.X - At.X) * (End.X - At.X)) + ((End.Y - At.Y) * (End.Y - At.Y)));
                (Int32 Bx, Int32 By) Cell = CellAt(Grid, At.X, At.Y);
                if (Cell == Previous)
                {
                    continue;
                }

                Stepped.Add(Cell);
                Previous = Cell;
                if (Cell == To)
                {
                    break;
                }
            }

            return Stepped;
        }

        /// <summary>
        /// Grows both ends across at-target ground until the line meets the minimum, or the field ends.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Piece">Line being grown.</param>
        /// <param name="Work">This side's leftover depth. A work cell met while growing is taken.</param>
        /// <param name="Other">The other side. Growth stops rather than pave through it.</param>
        /// <param name="Ux">Along-track east of the unflipped heading.</param>
        /// <param name="Uy">Along-track north.</param>
        private static void ExtendToLength
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Piece,
            Dictionary<(Int32 Bx, Int32 By), Double> Work,
            Dictionary<(Int32 Bx, Int32 By), Double> Other,
            Double Ux,
            Double Uy,
            Double MinimumM
            )
        {
            if ((Piece.Count == 0) || (BladeDown(Grid, Piece) + 1e-6 >= MinimumM))
            {
                return;
            }

            // Grow both ends, one cell at a time, and stop once the blade-down run is long enough.
            for (Int32 Step = 0; Step < 40; Step += 1)
            {
                if (BladeDown(Grid, Piece) + 1e-6 >= MinimumM)
                {
                    return;
                }

                Boolean Grew = false;
                for (Int32 End = 0; End < 2; End += 1)
                {
                    if (BladeDown(Grid, Piece) + 1e-6 >= MinimumM)
                    {
                        return;
                    }

                    Double Sign = End == 0 ? -1.0 : 1.0;
                    (Int32 Bx, Int32 By) Tip = End == 0 ? Piece[0].Cell : Piece[Piece.Count - 1].Cell;
                    (Double X, Double Y) At = Grid.CellCenterXy(Tip.Bx, Tip.By);
                    (Double X, Double Y) NextPoint = (
                        At.X + (Sign * Ux * Grid.GridSizeM),
                        At.Y + (Sign * Uy * Grid.GridSizeM));
                    if (!Grid.ContainsWorldXy(NextPoint.X, NextPoint.Y))
                    {
                        continue;
                    }

                    (Int32 Bx, Int32 By) Cell = CellAt(Grid, NextPoint.X, NextPoint.Y);
                    if (ContainsCell(Piece, Cell) || !Inside(Grid, Cell) || Blocks(Other, Cell))
                    {
                        continue;
                    }

                    Double Depth = 0.0;
                    if (Work.TryGetValue(Cell, out Double Have) && (Have > DEPTH_EPSILON_M))
                    {
                        Depth = Have;
                    }

                    if (End == 0)
                    {
                        Piece.Insert(0, (Cell, Depth));
                    }
                    else
                    {
                        Piece.Add((Cell, Depth));
                    }

                    Grew = true;
                }

                if (!Grew)
                {
                    return;
                }
            }
        }

        /// <summary>
        /// Pairs each cut line with the nearest fill line and builds one pass.
        /// A line that cannot pair puts its soil back in the pool.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Passes">Passes being filled, in serpentine order.</param>
        /// <param name="CutLines">Cut lines.</param>
        /// <param name="FillLines">Fill lines.</param>
        /// <param name="CutLeft">Cut still loose. Unpaired soil is returned here.</param>
        /// <param name="FillLeft">Fill still loose.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="FillPer">Fill bank cubic yards per metre.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        private static void Pair
            (
            Grid Grid,
            List<Pass> Passes,
            List<Line> CutLines,
            List<Line> FillLines,
            Dictionary<(Int32 Bx, Int32 By), Double> CutLeft,
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft,
            Double CutPer,
            Double FillPer,
            Double BowlBcy
            )
        {
            List<Boolean> FillUsed = new List<Boolean>();
            for (Int32 Index = 0; Index < FillLines.Count; Index += 1)
            {
                FillUsed.Add(false);
            }

            foreach (Line Cut in CutLines)
            {
                Int32 FillIndex = Nearest(Grid, Cut, FillLines, FillUsed);
                if (FillIndex < 0)
                {
                    Return(Cut, CutLeft);
                    continue;
                }

                Line Fill = FillLines[FillIndex];
                FillUsed[FillIndex] = true;
                Double CutBcy = Volume(Cut.Cells, CutPer);
                Double FillBcy = Volume(Fill.Cells, FillPer);
                Double Keep = Math.Min(CutBcy, FillBcy);
                if (BowlBcy > 0.0)
                {
                    Keep = Math.Min(Keep, BowlBcy);
                }

                if (!(Keep > RouteSoilBalance.TOLERANCE_BCY))
                {
                    Return(Cut, CutLeft);
                    Return(Fill, FillLeft);
                    continue;
                }

                Shave(Cut.Cells, CutPer, Keep, CutLeft);
                Shave(Fill.Cells, FillPer, Keep, FillLeft);
                if (!HasWork(Cut.Cells) || !HasWork(Fill.Cells))
                {
                    Return(Cut, CutLeft);
                    Return(Fill, FillLeft);
                    continue;
                }

                Pass Built = HaulBuilder.Passes.BuildPass(
                    Grid,
                    Cut.Cells,
                    Fill.Cells,
                    Volume(Cut.Cells, CutPer),
                    Obstacles.EMPTY_OBSTACLES,
                    Ordered: true);
                Built.RibbonOrder = true;
                Built.Stage = HaulStage.Flow;
                Built.SoilSource = RouteSoilSource.Cleanup;
                Built.CutHeadingDeg = Cut.HeadingDeg;
                Passes.Add(Built);
            }

            for (Int32 Index = 0; Index < FillLines.Count; Index += 1)
            {
                if (!FillUsed[Index])
                {
                    Return(FillLines[Index], FillLeft);
                }
            }
        }

        /// <summary>
        /// Puts a line's work depth back into the pool. Pads are dropped.
        /// </summary>
        /// <param name="Line">Line that was not hauled.</param>
        /// <param name="Pool">Pool that receives the depth.</param>
        private static void Return
            (
            Line Line,
            Dictionary<(Int32 Bx, Int32 By), Double> Pool
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Line.Cells)
            {
                if (!(Entry.DepthM > DEPTH_EPSILON_M))
                {
                    continue;
                }

                Pool.TryGetValue(Entry.Cell, out Double Have);
                Pool[Entry.Cell] = Have + Entry.DepthM;
            }
        }

        /// <summary>
        /// Reduces positive depth until the volume is the keep amount.
        /// Depth that is removed goes back to the pool. Pads stay, so the line keeps its length.
        /// </summary>
        /// <param name="Cells">Line cells. Updated in place.</param>
        /// <param name="Per">Bank cubic yards per metre.</param>
        /// <param name="KeepBcy">Volume to leave on the line.</param>
        /// <param name="Pool">Receives the shaved depth.</param>
        private static void Shave
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double Per,
            Double KeepBcy,
            Dictionary<(Int32 Bx, Int32 By), Double> Pool
            )
        {
            Double Have = Volume(Cells, Per);
            Double Drop = Have - KeepBcy;
            if (!(Drop > DEPTH_EPSILON_M) || !(Per > 0.0))
            {
                return;
            }

            for (Int32 Index = Cells.Count - 1; Index >= 0; Index -= 1)
            {
                if (!(Drop > DEPTH_EPSILON_M))
                {
                    break;
                }

                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                if (!(Entry.DepthM > DEPTH_EPSILON_M))
                {
                    continue;
                }

                Double CellBcy = Entry.DepthM * Per;
                if (CellBcy <= Drop + 1e-9)
                {
                    Pool.TryGetValue(Entry.Cell, out Double Back);
                    Pool[Entry.Cell] = Back + Entry.DepthM;
                    Cells[Index] = (Entry.Cell, 0.0);
                    Drop -= CellBcy;
                    continue;
                }

                Double KeepDepth = (CellBcy - Drop) / Per;
                Double Shaved = Entry.DepthM - KeepDepth;
                Pool.TryGetValue(Entry.Cell, out Double Partial);
                Pool[Entry.Cell] = Partial + Shaved;
                Cells[Index] = (Entry.Cell, KeepDepth);
                Drop = 0.0;
            }
        }

        /// <summary>Index of the nearest unused fill line. -1 when none remain.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cut">Cut line being paired.</param>
        /// <param name="Fills">Fill lines.</param>
        /// <param name="Used">True when that fill line is already paired.</param>
        /// <returns>The index, or -1.</returns>
        private static Int32 Nearest
            (
            Grid Grid,
            Line Cut,
            List<Line> Fills,
            List<Boolean> Used
            )
        {
            (Double X, Double Y) At = Centroid(Grid, Cut.Cells);
            Int32 Best = -1;
            Double BestD = Double.PositiveInfinity;
            for (Int32 Index = 0; Index < Fills.Count; Index += 1)
            {
                if (Used[Index])
                {
                    continue;
                }

                (Double X, Double Y) Other = Centroid(Grid, Fills[Index].Cells);
                Double Dx = Other.X - At.X;
                Double Dy = Other.Y - At.Y;
                Double Distance = (Dx * Dx) + (Dy * Dy);
                if (Distance < BestD)
                {
                    BestD = Distance;
                    Best = Index;
                }
            }

            return Best;
        }

        /// <summary>Records every remaining cell as finishing work.</summary>
        /// <param name="Output">Finishing list.</param>
        /// <param name="Left">Depth that never joined a line.</param>
        /// <param name="Kind">Cut or fill.</param>
        /// <param name="Per">Bank cubic yards per metre.</param>
        private static void Hand
            (
            List<FinishingCell> Output,
            Dictionary<(Int32 Bx, Int32 By), Double> Left,
            HaulLaneBuilder.WorkKind Kind,
            Double Per
            )
        {
            foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Left)
            {
                if (!(Entry.Value > DEPTH_EPSILON_M))
                {
                    continue;
                }

                // Scraper-depth leftovers are not land-plane work. They stay unplanned.
                if (SmallLoadRules.IsActive && GradeWork.IsScraperWork(Entry.Key.By, Entry.Key.Bx, Entry.Value))
                {
                    continue;
                }

                Output.Add(new FinishingCell(
                    Entry.Key.Bx,
                    Entry.Key.By,
                    Kind,
                    Entry.Value,
                    Entry.Value * Per));
            }
        }

        /// <summary>
        /// Long axis of the leftover cells, degrees from east.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cut">Cut cells.</param>
        /// <param name="Fill">Fill cells.</param>
        /// <returns>Heading in degrees.</returns>
        private static Double MajorAxisDeg
            (
            Grid Grid,
            Dictionary<(Int32 Bx, Int32 By), Double> Cut,
            Dictionary<(Int32 Bx, Int32 By), Double> Fill
            )
        {
            Double SumX = 0.0;
            Double SumY = 0.0;
            Int32 Count = 0;
            void Add(Dictionary<(Int32 Bx, Int32 By), Double> Cells)
            {
                foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Cells)
                {
                    (Double X, Double Y) At = Grid.CellCenterXy(Entry.Key.Bx, Entry.Key.By);
                    SumX += At.X;
                    SumY += At.Y;
                    Count += 1;
                }
            }

            Add(Cut);
            Add(Fill);
            if (Count < 2)
            {
                return 0.0;
            }

            Double MeanX = SumX / Count;
            Double MeanY = SumY / Count;
            Double VarX = 0.0;
            Double VarY = 0.0;
            Double Cov = 0.0;
            void Spread(Dictionary<(Int32 Bx, Int32 By), Double> Cells)
            {
                foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Cells)
                {
                    (Double X, Double Y) At = Grid.CellCenterXy(Entry.Key.Bx, Entry.Key.By);
                    Double Dx = At.X - MeanX;
                    Double Dy = At.Y - MeanY;
                    VarX += Dx * Dx;
                    VarY += Dy * Dy;
                    Cov += Dx * Dy;
                }
            }

            Spread(Cut);
            Spread(Fill);
            return 0.5 * Math.Atan2(2.0 * Cov, VarX - VarY) * 180.0 / Math.PI;
        }

        /// <summary>True when the blade-down length, including the end extension, meets the minimum.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cells">The line.</param>
        /// <param name="MinimumM">Required length in metres.</param>
        /// <returns>True when the line is long enough.</returns>
        private static Boolean LongEnough
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double MinimumM
            )
        {
            if (!(MinimumM > 0.0))
            {
                return Cells.Count > 0;
            }

            return BladeDown(Grid, Cells) + 1e-6 >= MinimumM;
        }

        /// <summary>Center span plus the coverage end extension.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cells">The line.</param>
        /// <returns>Metres.</returns>
        private static Double BladeDown
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            if (Cells.Count == 0)
            {
                return 0.0;
            }

            (Double X, Double Y) Start = Grid.CellCenterXy(Cells[0].Cell.Bx, Cells[0].Cell.By);
            (Int32 Bx, Int32 By) Last = Cells[Cells.Count - 1].Cell;
            (Double X, Double Y) End = Grid.CellCenterXy(Last.Bx, Last.By);
            Double Dx = End.X - Start.X;
            Double Dy = End.Y - Start.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy)) + (ENDPOINT_EXTENSION * Grid.GridSizeM);
        }

        /// <summary>True when some cell still has depth.</summary>
        /// <param name="Cells">A line.</param>
        /// <returns>True when there is work.</returns>
        private static Boolean HasWork
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM > DEPTH_EPSILON_M)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Bank volume of positive depths.</summary>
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
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM > 0.0)
                {
                    Sum += Entry.DepthM * Per;
                }
            }

            return Sum;
        }

        /// <summary>Mean of the cell centres.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cells">Cells.</param>
        /// <returns>The centroid.</returns>
        private static (Double X, Double Y) Centroid
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            Double X = 0.0;
            Double Y = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                (Double X, Double Y) At = Grid.CellCenterXy(Entry.Cell.Bx, Entry.Cell.By);
                X += At.X;
                Y += At.Y;
            }

            Double Count = Math.Max(1, Cells.Count);
            return (X / Count, Y / Count);
        }

        /// <summary>Sums depth by cell.</summary>
        /// <param name="Cells">Source entries. Null is an empty pool.</param>
        /// <returns>Depth by cell.</returns>
        private static Dictionary<(Int32 Bx, Int32 By), Double> Sum
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Depth =
                new Dictionary<(Int32 Bx, Int32 By), Double>();
            if (Cells == null)
            {
                return Depth;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!(Entry.DepthM > 0.0))
                {
                    continue;
                }

                Depth.TryGetValue(Entry.Cell, out Double Have);
                Depth[Entry.Cell] = Have + Entry.DepthM;
            }

            return Depth;
        }

        /// <summary>True when the other side still wants this cell.</summary>
        /// <param name="Other">The other side's depth.</param>
        /// <param name="Cell">Cell being paved.</param>
        /// <returns>True when the line should stop.</returns>
        private static Boolean Blocks
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Other,
            (Int32 Bx, Int32 By) Cell
            )
        {
            return Other.TryGetValue(Cell, out Double Depth) && (Depth > DEPTH_EPSILON_M);
        }

        /// <summary>True when the cell is inside the grid and valid.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cell">Cell to test.</param>
        /// <returns>True when the blade may cross it.</returns>
        private static Boolean Inside
            (
            Grid Grid,
            (Int32 Bx, Int32 By) Cell
            )
        {
            if ((Cell.Bx < 0) || (Cell.By < 0) || (Cell.Bx >= Grid.Width) || (Cell.By >= Grid.Height))
            {
                return false;
            }

            return Grid.Valid[Cell.By, Cell.Bx];
        }

        /// <summary>Cell containing a world point. Clamped to the grid.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <returns>The cell index.</returns>
        private static (Int32 Bx, Int32 By) CellAt
            (
            Grid Grid,
            Double X,
            Double Y
            )
        {
            Int32 Bx = (Int32)Math.Floor((X - Grid.MinX) / Grid.GridSizeM);
            Int32 By = (Int32)Math.Floor((Y - Grid.MinY) / Grid.GridSizeM);
            Bx = Math.Max(0, Math.Min(Grid.Width - 1, Bx));
            By = Math.Max(0, Math.Min(Grid.Height - 1, By));
            return (Bx, By);
        }

        /// <summary>True when the line already contains the cell.</summary>
        /// <param name="Cells">The line.</param>
        /// <param name="Cell">Cell to find.</param>
        /// <returns>True when it is present.</returns>
        private static Boolean ContainsCell
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            (Int32 Bx, Int32 By) Cell
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.Cell == Cell)
                {
                    return true;
                }
            }

            return false;
        }
    }
}

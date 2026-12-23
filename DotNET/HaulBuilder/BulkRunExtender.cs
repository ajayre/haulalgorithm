using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Before leftover packing, pulls an off-grade cell onto a bulk run that
    /// already drives its line. The blade stays on target, so the cell is cut
    /// or filled. A cell more than half a lane off the line stays loose.
    /// </summary>
    internal static class BulkRunExtender
    {
        /// <summary>A cell this close to zero depth is not work.</summary>
        private const Double DEPTH_EPSILON_M = 1e-4;

        /// <summary>
        /// Adds loose cells that lie on a bulk run, while the bowl has room
        /// for more cut or the trip still has load to place.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Passes">Bulk trips. A trip that gains a cell is replaced.</param>
        /// <param name="Loose">Depth not yet on any trip.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="LaneWidthM">One blade lane, in metres.</param>
        /// <returns>True when at least one cell was absorbed.</returns>
        internal static Boolean Extend
            (
            Grid Grid,
            List<Pass> Passes,
            IReadOnlyList<HaulDeferredWork> Loose,
            Double BowlBcy,
            Double LaneWidthM
            )
        {
            if ((Grid == null) || (Passes == null) || (Loose == null) || !(LaneWidthM > 0.0))
            {
                return false;
            }

            Dictionary<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By), Double> Left =
                new Dictionary<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By), Double>();
            foreach (HaulDeferredWork Entry in Loose)
            {
                if (!(Entry.DepthM > DEPTH_EPSILON_M))
                {
                    continue;
                }

                (HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By) Key =
                    (Entry.Kind, Entry.Cell.Bx, Entry.Cell.By);
                Left.TryGetValue(Key, out Double Have);
                Left[Key] = Have + Entry.DepthM;
            }

            if (Left.Count == 0)
            {
                return false;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            Double MaxDepthM = Grid.MaxDepthMm > 0.0
                ? Grid.MaxDepthMm / Constants.MILLIMETERS_PER_METER
                : Double.PositiveInfinity;
            Boolean Any = false;
            Int32 Guard = Left.Count + 2;
            while (Guard > 0)
            {
                Guard -= 1;
                // Cut and fill are taken together. A balanced trip cannot grow
                // one side alone, or the ledger rejects the plan.
                Balanced Best = null;
                for (Int32 PassIndex = 0; PassIndex < Passes.Count; PassIndex += 1)
                {
                    Pass Pass = Passes[PassIndex];
                    if ((Pass == null) || Pass.Finishing || (Pass.Stage == HaulStage.Road))
                    {
                        continue;
                    }

                    Candidate Cut = Closest(
                        Grid, Passes, PassIndex, true, Left, LaneWidthM, MaxDepthM);
                    Candidate Fill = Closest(
                        Grid, Passes, PassIndex, false, Left, LaneWidthM, MaxDepthM);
                    Balanced Move = Fit(Pass, PassIndex, Cut, Fill, BowlBcy, CutPer, FillPer);
                    if ((Move == null) || ((Best != null) && (Best.OutsideM <= Move.OutsideM + 1e-9)))
                    {
                        continue;
                    }

                    Best = Move;
                }

                if (Best == null)
                {
                    break;
                }

                Apply(Grid, Passes, Best, CutPer);
                Keep(Left, Best.Cut);
                Keep(Left, Best.Fill);
                Any = true;
                if (Left.Count == 0)
                {
                    break;
                }
            }

            return Any;
        }

        /// <summary>
        /// One loose cell a run can cover, and how far past the run it sits.
        /// </summary>
        private sealed class Candidate
        {
            /// <summary>Index of the trip that would take the cell.</summary>
            public Int32 PassIndex;

            /// <summary>True when the cell extends a cut run.</summary>
            public Boolean CutSide;

            /// <summary>Cut or fill.</summary>
            public HaulLaneBuilder.WorkKind Kind;

            /// <summary>The cell.</summary>
            public (Int32 Bx, Int32 By) Cell;

            /// <summary>Depth still loose before this take.</summary>
            public Double LooseDepthM;

            /// <summary>Depth this trip can take.</summary>
            public Double TakeM;

            /// <summary>Metres past the current run. Zero when the run already spans the cell.</summary>
            public Double OutsideM;

            /// <summary>Indices of the run inside the side list, in list order.</summary>
            public List<Int32> RunIndices;
        }

        /// <summary>
        /// A cut cell and the fill that places it, or one side when the trip already has slack.
        /// </summary>
        private sealed class Balanced
        {
            /// <summary>Trip that takes the cells.</summary>
            public Int32 PassIndex;

            /// <summary>Cut cell, or null when only fill is added.</summary>
            public Candidate Cut;

            /// <summary>Fill cell, or null when only cut is added.</summary>
            public Candidate Fill;

            /// <summary>How far the cells sit past their runs. Closer wins.</summary>
            public Double OutsideM;
        }

        /// <summary>
        /// Takes equal bank volume from a cut cell and a fill cell when the bowl has room.
        /// One side alone is taken only when the trip already has that much slack.
        /// </summary>
        /// <param name="Pass">Trip being extended.</param>
        /// <param name="PassIndex">Index of that trip.</param>
        /// <param name="Cut">Nearest loose cut on a cut line. May be null.</param>
        /// <param name="Fill">Nearest loose fill on a fill line. May be null.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="FillPer">Fill bank cubic yards per metre.</param>
        /// <returns>The move, or null when nothing fits.</returns>
        private static Balanced Fit
            (
            Pass Pass,
            Int32 PassIndex,
            Candidate Cut,
            Candidate Fill,
            Double BowlBcy,
            Double CutPer,
            Double FillPer
            )
        {
            Double CutBcy = Volume(Pass.CutCells, CutPer);
            Double FillBcy = Volume(Pass.FillCells, FillPer);
            Double BowlRoom = BowlBcy - CutBcy;
            Candidate UseCut = null;
            Candidate UseFill = null;
            if ((Cut != null) && (Fill != null) && (BowlRoom > DEPTH_EPSILON_M) && (CutPer > 0.0) && (FillPer > 0.0))
            {
                Double Take = Math.Min(Cut.TakeM * CutPer, Fill.TakeM * FillPer);
                Take = Math.Min(Take, BowlRoom);
                if (Take > DEPTH_EPSILON_M)
                {
                    UseCut = CopyTake(Cut, Take / CutPer);
                    UseFill = CopyTake(Fill, Take / FillPer);
                }
            }

            if ((UseCut == null) && (Fill != null) && (FillPer > 0.0))
            {
                // Load remains only when this trip cut more than it has placed.
                Double Room = CutBcy - FillBcy;
                Double Take = Math.Min(Fill.TakeM * FillPer, Room);
                if (Take > DEPTH_EPSILON_M)
                {
                    UseFill = CopyTake(Fill, Take / FillPer);
                }
            }

            if ((UseCut == null) && (UseFill == null) && (Cut != null) && (CutPer > 0.0))
            {
                Double Room = Math.Min(BowlRoom, FillBcy - CutBcy);
                Double Take = Math.Min(Cut.TakeM * CutPer, Room);
                if (Take > DEPTH_EPSILON_M)
                {
                    UseCut = CopyTake(Cut, Take / CutPer);
                }
            }

            if ((UseCut == null) && (UseFill == null))
            {
                return null;
            }

            Double Outside = 0.0;
            if (UseCut != null)
            {
                Outside += UseCut.OutsideM;
            }

            if (UseFill != null)
            {
                Outside += UseFill.OutsideM;
            }

            return new Balanced
            {
                PassIndex = PassIndex,
                Cut = UseCut,
                Fill = UseFill,
                OutsideM = Outside,
            };
        }

        /// <summary>A candidate that takes only the depth the balance allows.</summary>
        /// <param name="Source">The cell on the line.</param>
        /// <param name="TakeM">Depth to cut or fill.</param>
        /// <returns>The copy.</returns>
        private static Candidate CopyTake
            (
            Candidate Source,
            Double TakeM
            )
        {
            return new Candidate
            {
                PassIndex = Source.PassIndex,
                CutSide = Source.CutSide,
                Kind = Source.Kind,
                Cell = Source.Cell,
                LooseDepthM = Source.LooseDepthM,
                TakeM = TakeM,
                OutsideM = Source.OutsideM,
                RunIndices = Source.RunIndices,
            };
        }

        /// <summary>
        /// Puts unused depth back. A cell that was fully taken leaves the pool.
        /// </summary>
        /// <param name="Left">Depth still loose.</param>
        /// <param name="Taken">Cell this move used. Null when that side was not extended.</param>
        private static void Keep
            (
            Dictionary<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By), Double> Left,
            Candidate Taken
            )
        {
            if (Taken == null)
            {
                return;
            }

            (HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By) Key =
                (Taken.Kind, Taken.Cell.Bx, Taken.Cell.By);
            Double Remain = Taken.LooseDepthM - Taken.TakeM;
            if (Remain > DEPTH_EPSILON_M)
            {
                Left[Key] = Remain;
            }
            else
            {
                Left.Remove(Key);
            }
        }

        /// <summary>
        /// Keeps the closer cell. A hole the run already spans beats a cell past the end.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Passes">Trips.</param>
        /// <param name="PassIndex">Trip being measured.</param>
        /// <param name="CutSide">True to inspect cut runs.</param>
        /// <param name="Left">Depth still loose.</param>
        /// <param name="LaneWidthM">One lane, in metres.</param>
        /// <param name="MaxDepthM">Deepest one pass may cut or fill a cell.</param>
        /// <returns>The closest cell on a run, or null.</returns>
        private static Candidate Closest
            (
            Grid Grid,
            List<Pass> Passes,
            Int32 PassIndex,
            Boolean CutSide,
            Dictionary<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By), Double> Left,
            Double LaneWidthM,
            Double MaxDepthM
            )
        {
            Candidate Best = null;
            Pass Pass = Passes[PassIndex];
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Side =
                CutSide ? Pass.CutCells : Pass.FillCells;
            if ((Side == null) || (Side.Count < 2))
            {
                return null;
            }

            HaulLaneBuilder.WorkKind Kind = CutSide
                ? HaulLaneBuilder.WorkKind.Cut
                : HaulLaneBuilder.WorkKind.Fill;
            Double HalfLane = LaneWidthM * Constants.HALF_SCALE;
            List<List<Int32>> Runs = SplitRuns(Grid, Side, LaneWidthM);
            foreach (List<Int32> Run in Runs)
            {
                (Double X, Double Y) Start = Grid.CellCenterXy(Side[Run[0]].Cell.Bx, Side[Run[0]].Cell.By);
                (Int32 Bx, Int32 By) LastCell = Side[Run[Run.Count - 1]].Cell;
                (Double X, Double Y) End = Grid.CellCenterXy(LastCell.Bx, LastCell.By);
                Double Dx = End.X - Start.X;
                Double Dy = End.Y - Start.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                // Two cells a lane apart are a run. Two cells across a jump are not.
                if (!(Length > 1e-6) || ((Run.Count == 2) && (Length > (1.5 * LaneWidthM))))
                {
                    continue;
                }

                Double Ux = Dx / Length;
                Double Uy = Dy / Length;
                Double SpanMin = 0.0;
                Double SpanMax = 0.0;
                for (Int32 Index = 0; Index < Run.Count; Index += 1)
                {
                    (Double X, Double Y) At = Grid.CellCenterXy(
                        Side[Run[Index]].Cell.Bx,
                        Side[Run[Index]].Cell.By);
                    Double Along = ((At.X - Start.X) * Ux) + ((At.Y - Start.Y) * Uy);
                    SpanMin = Math.Min(SpanMin, Along);
                    SpanMax = Math.Max(SpanMax, Along);
                }

                foreach (KeyValuePair<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By), Double> Entry in Left)
                {
                    if ((Entry.Key.Kind != Kind) || !(Entry.Value > DEPTH_EPSILON_M))
                    {
                        continue;
                    }

                    (Int32 Bx, Int32 By) Cell = (Entry.Key.Bx, Entry.Key.By);
                    if (Listed(Side, Cell))
                    {
                        continue;
                    }

                    (Double X, Double Y) At = Grid.CellCenterXy(Cell.Bx, Cell.By);
                    Double RelX = At.X - Start.X;
                    Double RelY = At.Y - Start.Y;
                    Double Along = (RelX * Ux) + (RelY * Uy);
                    Double Lateral = Math.Abs((RelX * -Uy) + (RelY * Ux));
                    // Half a lane is the blade. Farther than that is the next lane, not this line.
                    if (Lateral > HalfLane + 1e-6)
                    {
                        continue;
                    }

                    Double Outside = 0.0;
                    if (Along < SpanMin)
                    {
                        Outside = SpanMin - Along;
                    }
                    else if (Along > SpanMax)
                    {
                        Outside = Along - SpanMax;
                    }

                    // One lane past the end is the next cell on this line. Farther waits for a sweep.
                    if (Outside > LaneWidthM + 1e-6)
                    {
                        continue;
                    }

                    Double Already = DepthOn(Side, Cell);
                    Double Room = MaxDepthM - Already;
                    Double Take = Math.Min(Entry.Value, Room);
                    if (!(Take > DEPTH_EPSILON_M))
                    {
                        continue;
                    }

                    if ((Best != null) && (Best.OutsideM <= Outside + 1e-9))
                    {
                        continue;
                    }

                    Best = new Candidate
                    {
                        PassIndex = PassIndex,
                        CutSide = CutSide,
                        Kind = Kind,
                        Cell = Cell,
                        LooseDepthM = Entry.Value,
                        TakeM = Take,
                        OutsideM = Outside,
                        RunIndices = Run,
                    };
                }
            }

            return Best;
        }

        /// <summary>
        /// Inserts the cells into their runs and rebuilds that trip once.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Passes">Trips. The chosen index is replaced.</param>
        /// <param name="Chosen">Cut and fill to add. Either side may be absent.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre of depth.</param>
        private static void Apply
            (
            Grid Grid,
            List<Pass> Passes,
            Balanced Chosen,
            Double CutPer
            )
        {
            Pass Pass = Passes[Chosen.PassIndex];
            List<Int32>? CutPieces;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut = Splice(
                Grid,
                Pass.CutCells,
                Chosen.Cut,
                PieceIndexes(Pass),
                out CutPieces);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = Splice(
                Grid,
                Pass.FillCells,
                Chosen.Fill,
                null,
                out _);
            Double Load = Volume(Cut, CutPer);
            (Int32 Bx, Int32 By) BeforeFirst = Cut.Count > 0 ? Cut[0].Cell : default;
            (Int32 Bx, Int32 By) BeforeLast = Cut.Count > 0 ? Cut[Cut.Count - 1].Cell : default;
            Int32 BeforeCount = Cut.Count;
            Pass Rebuilt;
            if ((Cut.Count == 0) || (Fill.Count == 0))
            {
                (Double X, Double Y) Anchor = Cut.Count > 0
                    ? Grid.CellCenterXy(Cut[0].Cell.Bx, Cut[0].Cell.By)
                    : Grid.CellCenterXy(Fill[0].Cell.Bx, Fill[0].Cell.By);
                Rebuilt = new Pass(Cut, Fill, Load, 0.0, Anchor, Anchor, Anchor, Anchor);
            }
            else
            {
                Rebuilt = HaulBuilder.Passes.BuildPass(
                    Grid,
                    Cut,
                    Fill,
                    Load,
                    Obstacles.EMPTY_OBSTACLES,
                    Ordered: true);
            }

            CopyIdentity(Pass, Rebuilt);
            if ((CutPieces != null)
                && (BeforeCount >= 2)
                && (Rebuilt.CutCells.Count == BeforeCount)
                && Rebuilt.CutCells[0].Cell.Equals(BeforeLast)
                && Rebuilt.CutCells[Rebuilt.CutCells.Count - 1].Cell.Equals(BeforeFirst)
                && !BeforeFirst.Equals(BeforeLast))
            {
                CutPieces.Reverse();
            }

            if (CutPieces != null)
            {
                // The added cell sits on a run the planner already chose, so it stays in that piece.
                Rebuilt.KeepPieces(CutPieces);
            }

            BladeUpCap.NoteCutAssembly(Rebuilt, Grid, "loose-cell splice");
            Passes[Chosen.PassIndex] = Rebuilt;
        }

        /// <summary>
        /// Inserts one cell into its run, in along-track order. The other cells stay put.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Side">Cells before the insert.</param>
        /// <param name="Chosen">Cell to insert. Null leaves the list unchanged.</param>
        /// <param name="OldPieces">Piece index of each cell in <paramref name="Side"/>. Null when the haul was not marked.</param>
        /// <param name="NewPieces">Piece index of each returned cell. Null when there was no mark.</param>
        /// <returns>The side, with the cell added when there is one.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Splice
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Side,
            Candidate Chosen,
            List<Int32>? OldPieces,
            out List<Int32>? NewPieces
            )
        {
            if ((Chosen == null) || (Side == null))
            {
                NewPieces = OldPieces == null
                    ? null
                    : new List<Int32>(OldPieces);
                return Side;
            }

            HashSet<Int32> RunSet = new HashSet<Int32>(Chosen.RunIndices);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> RunCells =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (Int32 Index in Chosen.RunIndices)
            {
                RunCells.Add(Side[Index]);
            }

            (Double X, Double Y) Start = Grid.CellCenterXy(RunCells[0].Cell.Bx, RunCells[0].Cell.By);
            (Int32 Bx, Int32 By) Last = RunCells[RunCells.Count - 1].Cell;
            (Double X, Double Y) End = Grid.CellCenterXy(Last.Bx, Last.By);
            Double Dx = End.X - Start.X;
            Double Dy = End.Y - Start.Y;
            Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
            Double Ux = Dx / Math.Max(Length, 1e-6);
            Double Uy = Dy / Math.Max(Length, 1e-6);
            (Double X, Double Y) At = Grid.CellCenterXy(Chosen.Cell.Bx, Chosen.Cell.By);
            Double Along = ((At.X - Start.X) * Ux) + ((At.Y - Start.Y) * Uy);
            Int32 InsertAt = RunCells.Count;
            for (Int32 Index = 0; Index < RunCells.Count; Index += 1)
            {
                (Double X, Double Y) Have = Grid.CellCenterXy(
                    RunCells[Index].Cell.Bx,
                    RunCells[Index].Cell.By);
                Double HaveAlong = ((Have.X - Start.X) * Ux) + ((Have.Y - Start.Y) * Uy);
                if (Along < HaveAlong)
                {
                    InsertAt = Index;
                    break;
                }
            }

            RunCells.Insert(InsertAt, (Chosen.Cell, Chosen.TakeM));
            // The new cell joins the run it landed on. That run's piece is the neighbor it sits beside.
            Int32 InsertedPiece = 0;
            List<Int32>? RunPieces = null;
            if ((OldPieces != null) && (OldPieces.Count == Side.Count))
            {
                Int32 Neighbor = InsertAt < Chosen.RunIndices.Count
                    ? Chosen.RunIndices[InsertAt]
                    : Chosen.RunIndices[Chosen.RunIndices.Count - 1];
                InsertedPiece = OldPieces[Neighbor];
                RunPieces = new List<Int32>();
                for (Int32 Index = 0; Index < Chosen.RunIndices.Count; Index += 1)
                {
                    RunPieces.Add(OldPieces[Chosen.RunIndices[Index]]);
                }

                RunPieces.Insert(InsertAt, InsertedPiece);
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Next =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            NewPieces = OldPieces == null ? null : new List<Int32>();
            Boolean Emitted = false;
            for (Int32 Index = 0; Index < Side.Count; Index += 1)
            {
                if (!RunSet.Contains(Index))
                {
                    Next.Add(Side[Index]);
                    if (NewPieces != null)
                    {
                        NewPieces.Add(OldPieces![Index]);
                    }

                    continue;
                }

                if (!Emitted)
                {
                    Next.AddRange(RunCells);
                    if ((NewPieces != null) && (RunPieces != null))
                    {
                        NewPieces.AddRange(RunPieces);
                    }

                    Emitted = true;
                }
            }

            return Next;
        }

        /// <summary>
        /// Piece index of each cut cell. Null when the haul was not marked.
        /// </summary>
        /// <param name="Pass">Haul the extender is about to rebuild.</param>
        /// <returns>One index per cut cell, or null.</returns>
        private static List<Int32>? PieceIndexes
            (
            Pass Pass
            )
        {
            if ((Pass.CutCells == null) || (Pass.CutPieceEnds == null) || (Pass.CutPieceEnds.Count == 0)
                || (Pass.CutPieceEnds[Pass.CutPieceEnds.Count - 1] != Pass.CutCells.Count))
            {
                return null;
            }

            List<Int32> Indexes = new List<Int32>(Pass.CutCells.Count);
            Int32 Piece = 0;
            for (Int32 Index = 0; Index < Pass.CutCells.Count; Index += 1)
            {
                while ((Piece < Pass.CutPieceEnds.Count) && (Index >= Pass.CutPieceEnds[Piece]))
                {
                    Piece += 1;
                }

                if (Piece >= Pass.CutPieceEnds.Count)
                {
                    return null;
                }

                Indexes.Add(Piece);
            }

            return Indexes;
        }

        /// <summary>
        /// Splits a side into straight runs. A step onto the next lane starts a new run.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Side">Cells in drive order.</param>
        /// <param name="LaneWidthM">One lane, in metres.</param>
        /// <returns>Each run is at least two cells.</returns>
        private static List<List<Int32>> SplitRuns
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Side,
            Double LaneWidthM
            )
        {
            List<List<Int32>> Runs = new List<List<Int32>>();
            Int32 Index = 0;
            Double HalfLane = LaneWidthM * Constants.HALF_SCALE;
            while (Index < Side.Count - 1)
            {
                (Double X, Double Y) Origin = Grid.CellCenterXy(Side[Index].Cell.Bx, Side[Index].Cell.By);
                (Double X, Double Y) Next = Grid.CellCenterXy(Side[Index + 1].Cell.Bx, Side[Index + 1].Cell.By);
                Double Dx = Next.X - Origin.X;
                Double Dy = Next.Y - Origin.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (!(Length > 1e-6))
                {
                    Index += 1;
                    continue;
                }

                Double Ux = Dx / Length;
                Double Uy = Dy / Length;
                Int32 End = Index + 1;
                while (End + 1 < Side.Count)
                {
                    (Double X, Double Y) At = Grid.CellCenterXy(Side[End + 1].Cell.Bx, Side[End + 1].Cell.By);
                    (Double X, Double Y) Prev = Grid.CellCenterXy(Side[End].Cell.Bx, Side[End].Cell.By);
                    Double RelX = At.X - Origin.X;
                    Double RelY = At.Y - Origin.Y;
                    Double Lateral = Math.Abs((RelX * -Uy) + (RelY * Ux));
                    Double StepX = At.X - Prev.X;
                    Double StepY = At.Y - Prev.Y;
                    Double Step = Math.Sqrt((StepX * StepX) + (StepY * StepY));
                    Double Forward = (StepX * Ux) + (StepY * Uy);
                    // A jump to the next lane, or a gap longer than two cells, is a new run.
                    if ((Lateral > HalfLane + 1e-6)
                        || (Forward <= 0.0)
                        || (Step > (2.0 * LaneWidthM) + 1e-6))
                    {
                        break;
                    }

                    End += 1;
                }

                if (End > Index)
                {
                    List<Int32> Run = new List<Int32>();
                    for (Int32 Cursor = Index; Cursor <= End; Cursor += 1)
                    {
                        Run.Add(Cursor);
                    }

                    Runs.Add(Run);
                }

                Index = End;
            }

            return Runs;
        }

        /// <summary>
        /// Copies the labels a rebuilt trip must keep.
        /// </summary>
        /// <param name="From">Trip before the cell was added.</param>
        /// <param name="To">Trip built from the extended cells.</param>
        private static void CopyIdentity
            (
            Pass From,
            Pass To
            )
        {
            To.CutHeadingDeg = From.CutHeadingDeg;
            To.FillHeadingDeg = From.FillHeadingDeg;
            To.Stage = From.Stage;
            To.RibbonOrder = From.RibbonOrder;
            WalkPath.Carry(From.CutCells, To.CutCells);
            WalkPath.Carry(From.FillCells, To.FillCells);
            // Same cut cells, so the piece boundaries still name the strips the planner chose.
            if ((From.CutPieceEnds != null)
                && (From.CutPieceEnds.Count > 0)
                && (From.CutCells != null)
                && (To.CutCells != null)
                && (From.CutCells.Count == To.CutCells.Count)
                && (From.CutPieceEnds[From.CutPieceEnds.Count - 1] == To.CutCells.Count))
            {
                To.CutPieceEnds = new List<Int32>(From.CutPieceEnds);
                To.CutPieceStamp = To.CutPieceEnds.Count;
            }
            To.StackedLifts = From.StackedLifts;
            To.Finishing = From.Finishing;
            To.SoilSource = From.SoilSource;
            To.LastTouchedRoute = From.LastTouchedRoute;
            To.AreaCutPasses = From.AreaCutPasses;
            To.AreaFillPasses = From.AreaFillPasses;
            To.AreaDirX = From.AreaDirX;
            To.AreaDirY = From.AreaDirY;
            To.AreaCutOutline = From.AreaCutOutline;
            To.AreaFillOutline = From.AreaFillOutline;
            To.AreaCutPiece = From.AreaCutPiece;
            To.AreaFillPiece = From.AreaFillPiece;
        }

        /// <summary>True when the side already names the cell.</summary>
        /// <param name="Side">Cells on the trip.</param>
        /// <param name="Cell">Cell to find.</param>
        /// <returns>True when it is already listed.</returns>
        private static Boolean Listed
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Side,
            (Int32 Bx, Int32 By) Cell
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Side)
            {
                if (Entry.Cell == Cell)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Depth already listed for a cell. Zero when it is absent.</summary>
        /// <param name="Side">Cells on the trip.</param>
        /// <param name="Cell">Cell to measure.</param>
        /// <returns>Metres.</returns>
        private static Double DepthOn
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Side,
            (Int32 Bx, Int32 By) Cell
            )
        {
            Double Sum = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Side)
            {
                if (Entry.Cell == Cell)
                {
                    Sum += Entry.DepthM;
                }
            }

            return Sum;
        }

        /// <summary>Bank volume of positive depths.</summary>
        /// <param name="Cells">Cells and depths.</param>
        /// <param name="Per">Bank cubic yards per metre of depth.</param>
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

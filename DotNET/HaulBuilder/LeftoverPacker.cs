using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Packs leftover cut into trips. After the bulk stages, cluster passes and
    /// short flow or thin-cut passes share one pool. A trip takes every cut
    /// fragment first, then every fill fragment, each set in one serpentine
    /// sweep. A fragment is added only when the extra drive is cheaper than its
    /// share of a separate trip, and a trip stops at the fragment cap.
    /// </summary>
    internal static class LeftoverPacker
    {
        /// <summary>Cut and fill of one packed trip must match at least this closely.</summary>
        private const Double BALANCE_TOLERANCE_BCY = 1e-8;

        /// <summary>Steps to the four edge-adjacent cells.</summary>
        private static readonly (Int32 Dx, Int32 Dy)[] OrthogonalSteps =
        {
            (1, 0),
            (-1, 0),
            (0, 1),
            (0, -1),
        };

        /// <summary>Passes built from deferred cells, plus the depth that could not be paired.</summary>
        internal sealed class CellPackResult
        {
            /// <summary>
            /// Initializes one cell-pack result.
            /// </summary>
            /// <param name="Passes">Trips built from the cells.</param>
            /// <param name="AssignedCutBcy">Cut volume placed on those trips.</param>
            /// <param name="UnusedCut">Cut depth that stayed off every trip.</param>
            /// <param name="UnusedFill">Fill depth that stayed off every trip.</param>
            public CellPackResult
                (
                List<Pass> Passes,
                Double AssignedCutBcy,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> UnusedCut,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> UnusedFill
                )
            {
                this.Passes = Passes;
                this.AssignedCutBcy = AssignedCutBcy;
                this.UnusedCut = UnusedCut;
                this.UnusedFill = UnusedFill;
            }

            /// <summary>Gets the trips.</summary>
            public List<Pass> Passes { get; }

            /// <summary>Gets the cut volume placed on the trips, in bank cubic yards.</summary>
            public Double AssignedCutBcy { get; }

            /// <summary>Gets cut depth that stayed off every trip.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> UnusedCut { get; }

            /// <summary>Gets fill depth that stayed off every trip.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> UnusedFill { get; }
        }

        /// <summary>
        /// One cut fragment and the fill that travels with it.
        /// </summary>
        private sealed class Fragment
        {
            /// <summary>Original pass. Null after several edge passes are merged into one run.</summary>
            public Pass Source;

            /// <summary>Cut cells and depths.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut;

            /// <summary>Fill cells and depths.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill;

            /// <summary>Stage of the pass this fragment came from.</summary>
            public HaulStage Stage;

            /// <summary>True when the source already recorded more than one lift.</summary>
            public Boolean StackedLifts;

            /// <summary>Cut volume in bank cubic yards.</summary>
            public Double LoadBcy;

            /// <summary>East of the cut centroid, in metres.</summary>
            public Double CentroidX;

            /// <summary>North of the cut centroid, in metres.</summary>
            public Double CentroidY;

            /// <summary>East of the last cut cell, in metres.</summary>
            public Double EndX;

            /// <summary>North of the last cut cell, in metres.</summary>
            public Double EndY;

            /// <summary>Index of the earliest source pass.</summary>
            public Int32 OriginalIndex;

            /// <summary>True when this fragment is a short flow or thin-cut trip that must be topped up.</summary>
            public Boolean Seed;

            /// <summary>True when every cut cell sits on the field boundary.</summary>
            public Boolean BoundaryRun;

            /// <summary>Direction of the cut, in degrees. The sweep runs along this axis.</summary>
            public Double HeadingDeg;

            /// <summary>True once a trip has taken this fragment.</summary>
            public Boolean Used;
        }

        /// <summary>
        /// A connected patch of cut cells that has not been given fill yet.
        /// </summary>
        private sealed class CutPiece
        {
            /// <summary>Cut cells in drive order.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells;

            /// <summary>True when every cell sits on the field boundary.</summary>
            public Boolean BoundaryRun;

            /// <summary>Cut volume in bank cubic yards.</summary>
            public Double LoadBcy;

            /// <summary>East of the cut centroid, in metres.</summary>
            public Double CentroidX;

            /// <summary>North of the cut centroid, in metres.</summary>
            public Double CentroidY;

            /// <summary>East of the last cut cell, in metres.</summary>
            public Double EndX;

            /// <summary>North of the last cut cell, in metres.</summary>
            public Double EndY;

            /// <summary>Direction of the cut, in degrees. The sweep runs along this axis.</summary>
            public Double HeadingDeg;

            /// <summary>True once a trip has taken this piece.</summary>
            public Boolean Used;

            /// <summary>
            /// True when this piece already failed as its own trip.
            /// A later, larger trip may still absorb it. It does not start another trip.
            /// </summary>
            public Boolean Failed;
        }

        /// <summary>
        /// Tops up short flow and thin-cut trips, then packs cluster passes and
        /// whatever is still in the pool. Returns the same list when nothing was pooled.
        /// </summary>
        /// <param name="Passes">Passes from the bulk stages, in plan order.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="ReachM">How far a fragment may sit from the trip, in metres.</param>
        /// <param name="MinTripLoadPct">Fraction of the bowl below which a flow or thin-cut trip is topped up.</param>
        /// <returns>The plan with leftovers packed.</returns>
        internal static List<Pass> PackPasses
            (
            List<Pass> Passes,
            Grid Grid,
            Double BowlBcy,
            Double ReachM,
            Double MinTripLoadPct
            )
        {
            if ((Passes == null) || (Passes.Count == 0) || (BowlBcy <= 0.0))
            {
                return Passes;
            }

            Boolean[] Pooled = new Boolean[Passes.Count];
            List<Fragment> Pool = new List<Fragment>();
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                if (!ShouldPool(Pass, BowlBcy, MinTripLoadPct))
                {
                    continue;
                }

                Pooled[Index] = true;
                Pool.Add(FromPass(Pass, Index, Grid));
            }

            if (Pool.Count == 0)
            {
                return Passes;
            }

            // Edge scraps that touch become one run before nearest-neighbour packing.
            List<Fragment> Merged = MergeBoundaryRuns(Pool, Grid, BowlBcy);
            Fragment[] Slot = new Fragment[Passes.Count];
            foreach (Fragment Frag in Merged)
            {
                if ((Frag.OriginalIndex >= 0)
                    && (Frag.OriginalIndex < Slot.Length)
                    && (Slot[Frag.OriginalIndex] == null))
                {
                    Slot[Frag.OriginalIndex] = Frag;
                }
            }

            List<Pass> Output = new List<Pass>();
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                if (!Pooled[Index])
                {
                    Output.Add(Passes[Index]);
                    continue;
                }

                Fragment Frag = Slot[Index];
                // Clusters wait for the pool. A fragment merged into an earlier run is already gone.
                if ((Frag == null) || Frag.Used || !Frag.Seed)
                {
                    continue;
                }

                Output.AddRange(BuildTrip(Frag, Merged, Grid, BowlBcy, ReachM));
            }

            foreach (Fragment Frag in Merged)
            {
                if (Frag.Used)
                {
                    continue;
                }

                Output.AddRange(BuildTrip(Frag, Merged, Grid, BowlBcy, ReachM));
            }

            return Output;
        }

        /// <summary>
        /// Packs deferred cut cells into trips and pairs each trip with the nearest fill.
        /// Boundary cells that touch are one run, not one trip per cell.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutCells">Deferred cut cells.</param>
        /// <param name="FillCells">Deferred fill cells.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="ReachM">How far a fragment may sit from the trip, in metres.</param>
        /// <returns>The trips and the depth that could not be paired.</returns>
        internal static CellPackResult PackCells
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells,
            Double BowlBcy,
            Double ReachM
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> CutOriginal = Aggregate(CutCells);
            Dictionary<(Int32 Bx, Int32 By), Double> FillOriginal = Aggregate(FillCells);
            // TakeFill spends this copy. The remainder is original minus what the passes kept.
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft =
                new Dictionary<(Int32 Bx, Int32 By), Double>(FillOriginal);
            if ((BowlBcy <= 0.0) || (CutOriginal.Count == 0) || (FillOriginal.Count == 0))
            {
                return new CellPackResult(
                    new List<Pass>(),
                    0.0,
                    EntriesOf(CutOriginal),
                    EntriesOf(FillOriginal));
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            if ((CutPer <= 0.0) || (FillPer <= 0.0))
            {
                return new CellPackResult(
                    new List<Pass>(),
                    0.0,
                    EntriesOf(CutOriginal),
                    EntriesOf(FillOriginal));
            }

            List<CutPiece> Pieces = BuildPieces(CutOriginal, Grid, BowlBcy, CutPer);
            // A large piece seeds first, so a nearby scrap joins that trip instead of hauling alone.
            Pieces.Sort((Left, Right) => Right.LoadBcy.CompareTo(Left.LoadBcy));
            List<Pass> Passes = new List<Pass>();
            Double Assigned = 0.0;
            foreach (CutPiece Piece in Pieces)
            {
                if (Piece.Used || Piece.Failed)
                {
                    continue;
                }

                List<CutPiece> Group = GatherPieces(Piece, Pieces, FillLeft, Grid, BowlBcy, ReachM);
                Pass Built = BuildCellTrip(Group, FillLeft, Grid, BowlBcy, ReachM, CutPer, FillPer);
                if (Built == null)
                {
                    // The haul was not worth this seed. Free the neighbours so another trip can take them.
                    foreach (CutPiece Member in Group)
                    {
                        Member.Used = false;
                    }

                    Piece.Failed = true;
                    continue;
                }

                Passes.Add(Built);
                Assigned += Built.LoadBcy;
            }

            return new CellPackResult(
                Passes,
                Assigned,
                Remainder(CutOriginal, Passes, true),
                Remainder(FillOriginal, Passes, false));
        }

        /// <summary>
        /// True when this pass belongs in the leftover pool.
        /// Clusters always do. Flow and thin-cut do when they are under the minimum load.
        /// </summary>
        /// <param name="Pass">Pass to test.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="MinTripLoadPct">Fraction of the bowl that is still a short trip.</param>
        /// <returns>True when the pass should be packed.</returns>
        private static Boolean ShouldPool
            (
            Pass Pass,
            Double BowlBcy,
            Double MinTripLoadPct
            )
        {
            if ((Pass.CutCells.Count == 0) || (Pass.FillCells.Count == 0))
            {
                return false;
            }

            if (Pass.Stage == HaulStage.Clusters)
            {
                return true;
            }

            if ((Pass.Stage == HaulStage.Flow) || (Pass.Stage == HaulStage.ThinCut))
            {
                return Pass.LoadBcy < ((MinTripLoadPct * BowlBcy) - BALANCE_TOLERANCE_BCY);
            }

            return false;
        }

        /// <summary>
        /// Copies one pass into a fragment without taking ownership of its cell lists.
        /// </summary>
        /// <param name="Pass">Source pass.</param>
        /// <param name="Index">Index in the plan.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The fragment.</returns>
        private static Fragment FromPass
            (
            Pass Pass,
            Int32 Index,
            Grid Grid
            )
        {
            Fragment Frag = new Fragment
            {
                Source = Pass,
                Cut = Pass.CutCells,
                Fill = Pass.FillCells,
                Stage = Pass.Stage,
                StackedLifts = Pass.StackedLifts,
                LoadBcy = Pass.LoadBcy,
                OriginalIndex = Index,
                Seed = Pass.Stage != HaulStage.Clusters,
                HeadingDeg = Pass.CutHeadingDeg ?? 0.0,
            };
            SetGeometry(Frag, Grid);
            return Frag;
        }

        /// <summary>
        /// Merges edge fragments that touch into one run along the boundary.
        /// </summary>
        /// <param name="Fragments">Pool before the merge.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity. Fragments are not joined past one bowl.</param>
        /// <returns>The pool, with touching edge fragments combined.</returns>
        private static List<Fragment> MergeBoundaryRuns
            (
            List<Fragment> Fragments,
            Grid Grid,
            Double BowlBcy
            )
        {
            Int32 Count = Fragments.Count;
            Boolean[] Edge = new Boolean[Count];
            Double[] RunBcy = new Double[Count];
            Int32[] Parent = new Int32[Count];
            for (Int32 Index = 0; Index < Count; Index += 1)
            {
                Edge[Index] = IsEdgeFragment(Fragments[Index], Grid);
                Fragments[Index].BoundaryRun = Edge[Index];
                Parent[Index] = Index;
                RunBcy[Index] = Fragments[Index].LoadBcy;
            }

            for (Int32 Left = 0; Left < Count; Left += 1)
            {
                if (!Edge[Left])
                {
                    continue;
                }

                for (Int32 Right = Left + 1; Right < Count; Right += 1)
                {
                    if (!Edge[Right])
                    {
                        continue;
                    }

                    if (!FragmentsTouch(Fragments[Left], Fragments[Right]))
                    {
                        continue;
                    }

                    Int32 A = FindRoot(Parent, Left);
                    Int32 B = FindRoot(Parent, Right);
                    // A run becomes one trip. Soil past one bowl would be shaved off and never hauled.
                    if ((A != B) && ((RunBcy[A] + RunBcy[B]) <= (BowlBcy + BALANCE_TOLERANCE_BCY)))
                    {
                        Parent[B] = A;
                        RunBcy[A] += RunBcy[B];
                    }
                }
            }

            Dictionary<Int32, List<Int32>> Groups = new Dictionary<Int32, List<Int32>>();
            List<Fragment> Output = new List<Fragment>();
            for (Int32 Index = 0; Index < Count; Index += 1)
            {
                if (!Edge[Index])
                {
                    Output.Add(Fragments[Index]);
                    continue;
                }

                Int32 Root = FindRoot(Parent, Index);
                if (!Groups.TryGetValue(Root, out List<Int32> Members))
                {
                    Members = new List<Int32>();
                    Groups[Root] = Members;
                }

                Members.Add(Index);
            }

            foreach (List<Int32> Members in Groups.Values)
            {
                if (Members.Count == 1)
                {
                    Output.Add(Fragments[Members[0]]);
                    continue;
                }

                Output.Add(CombineEdge(Fragments, Members, Grid));
            }

            return Output;
        }

        /// <summary>
        /// Finds the root of a union-find parent, compressing the path.
        /// </summary>
        /// <param name="Parent">Parent of each index.</param>
        /// <param name="Index">Index to look up.</param>
        /// <returns>The root index.</returns>
        private static Int32 FindRoot
            (
            Int32[] Parent,
            Int32 Index
            )
        {
            Int32 Root = Index;
            while (Parent[Root] != Root)
            {
                Root = Parent[Root];
            }

            while (Parent[Index] != Root)
            {
                Int32 Next = Parent[Index];
                Parent[Index] = Root;
                Index = Next;
            }

            return Root;
        }

        /// <summary>
        /// True when every cut cell of the fragment is on the field boundary.
        /// </summary>
        /// <param name="Frag">Fragment to test.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>True when the fragment is an edge run.</returns>
        private static Boolean IsEdgeFragment
            (
            Fragment Frag,
            Grid Grid
            )
        {
            if ((Frag.Cut == null) || (Frag.Cut.Count == 0))
            {
                return false;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Frag.Cut)
            {
                if (!IsBoundaryCell(Grid, Entry.Cell.Bx, Entry.Cell.By))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// True when a cell has a side that leaves the field.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <returns>True when the cell is on the boundary.</returns>
        private static Boolean IsBoundaryCell
            (
            Grid Grid,
            Int32 Bx,
            Int32 By
            )
        {
            foreach ((Int32 Dx, Int32 Dy) Step in OrthogonalSteps)
            {
                Int32 Nx = Bx + Step.Dx;
                Int32 Ny = By + Step.Dy;
                if ((Nx < 0) || (Ny < 0) || (Nx >= Grid.Width) || (Ny >= Grid.Height))
                {
                    return true;
                }

                if (!Grid.Valid[Ny, Nx])
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when two fragments share a side or a corner.
        /// </summary>
        /// <param name="Left">First fragment.</param>
        /// <param name="Right">Second fragment.</param>
        /// <returns>True when they should be one boundary run.</returns>
        private static Boolean FragmentsTouch
            (
            Fragment Left,
            Fragment Right
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) A in Left.Cut)
            {
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) B in Right.Cut)
                {
                    Int32 Gap = Math.Max(
                        Math.Abs(A.Cell.Bx - B.Cell.Bx),
                        Math.Abs(A.Cell.By - B.Cell.By));
                    if (Gap <= 1)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Builds one edge run from fragments that touch, ordered along the boundary.
        /// </summary>
        /// <param name="Fragments">The whole pool.</param>
        /// <param name="Members">Indexes of the fragments being combined.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The combined fragment. It has no source pass.</returns>
        private static Fragment CombineEdge
            (
            List<Fragment> Fragments,
            List<Int32> Members,
            Grid Grid
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cuts =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (Int32 Index in Members)
            {
                Cuts.AddRange(Fragments[Index].Cut);
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Ordered = ChainOrder(Cuts);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fills =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            HashSet<Int32> Seen = new HashSet<Int32>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Ordered)
            {
                foreach (Int32 Index in Members)
                {
                    if (Seen.Contains(Index))
                    {
                        continue;
                    }

                    if (!ContainsCell(Fragments[Index].Cut, Entry.Cell))
                    {
                        continue;
                    }

                    Seen.Add(Index);
                    Fills.AddRange(Fragments[Index].Fill);
                }
            }

            // A fragment the walk did not name still owns fill. Keep it.
            foreach (Int32 Index in Members)
            {
                if (Seen.Add(Index))
                {
                    Fills.AddRange(Fragments[Index].Fill);
                }
            }

            Fragment Combined = new Fragment
            {
                Cut = Ordered,
                Fill = Fills,
                BoundaryRun = true,
                Seed = false,
                OriginalIndex = Int32.MaxValue,
                LoadBcy = 0.0,
                Stage = HaulStage.Flow,
            };
            foreach (Int32 Index in Members)
            {
                Fragment Member = Fragments[Index];
                Combined.LoadBcy += Member.LoadBcy;
                Combined.StackedLifts = Combined.StackedLifts || Member.StackedLifts;
                if (Member.Seed)
                {
                    Combined.Seed = true;
                }

                if (Member.OriginalIndex < Combined.OriginalIndex)
                {
                    Combined.OriginalIndex = Member.OriginalIndex;
                    Combined.Stage = Member.Stage;
                }

                if (Member.LoadBcy > Fragments[Members[0]].LoadBcy)
                {
                    Combined.Stage = Member.Stage;
                }
            }

            // The stage above used the first member as the bar. Use the largest load.
            Double BestLoad = -1.0;
            foreach (Int32 Index in Members)
            {
                Fragment Member = Fragments[Index];
                if (Member.LoadBcy > BestLoad)
                {
                    BestLoad = Member.LoadBcy;
                    Combined.Stage = Member.Stage;
                }
            }

            SetGeometry(Combined, Grid);
            return Combined;
        }

        /// <summary>
        /// True when the cell list contains a cell.
        /// </summary>
        /// <param name="Cells">Cells to search.</param>
        /// <param name="Cell">Cell to find.</param>
        /// <returns>True when the cell is present.</returns>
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

        /// <summary>
        /// Starts a trip at one fragment and adds others inside the reach until the bowl can carry.
        /// </summary>
        /// <param name="Seed">Fragment the trip starts from. Marked used.</param>
        /// <param name="Pool">Every fragment still available.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="ReachM">Reach in metres.</param>
        /// <returns>The trip, or the original passes when they cannot be rebuilt.</returns>
        private static List<Pass> BuildTrip
            (
            Fragment Seed,
            List<Fragment> Pool,
            Grid Grid,
            Double BowlBcy,
            Double ReachM
            )
        {
            List<Fragment> Members = new List<Fragment>();
            Members.Add(Seed);
            Seed.Used = true;
            Double Load = Seed.LoadBcy;
            Double EndX = Seed.EndX;
            Double EndY = Seed.EndY;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PreviousCut = Seed.Cut;
            Double Carry = SmallLoadRules.CARRY_LOAD_FRACTION * BowlBcy;
            Int32 FragmentCap = Math.Max(1, SmallLoadRules.MaxFragmentsPerTrip);
            Double Heading = Seed.HeadingDeg;
            if (Math.Abs(Heading) <= BALANCE_TOLERANCE_BCY)
            {
                Heading = HeadingOfCells(Seed.Cut, Grid);
            }

            // The sweep order is the visit order. A fragment that fails the time
            // test stays in the pool for a later trip instead of being hopped to.
            List<Fragment> Sweep = Serpentine(
                Pool,
                Item => (Item.CentroidX, Item.CentroidY),
                Heading,
                Grid.GridSizeM);
            foreach (Fragment Candidate in Sweep)
            {
                if (Members.Count >= FragmentCap)
                {
                    break;
                }

                if (Load >= Carry)
                {
                    break;
                }

                if (Candidate.Used || ReferenceEquals(Candidate, Seed))
                {
                    continue;
                }

                if ((Candidate.Cut.Count == 0) || (Candidate.Fill.Count == 0))
                {
                    continue;
                }

                // A fragment that would overflow the bowl waits for its own trip.
                if ((Load + Candidate.LoadBcy) > (BowlBcy + BALANCE_TOLERANCE_BCY))
                {
                    continue;
                }

                Double FromSeed = Gap(Seed.CentroidX, Seed.CentroidY, Candidate.CentroidX, Candidate.CentroidY);
                if (FromSeed > ReachM)
                {
                    continue;
                }

                Double ExtraM = Gap(EndX, EndY, Candidate.CentroidX, Candidate.CentroidY);
                Double HaulM = HaulToFill(Candidate, Grid);
                Double SoloS = SoloTripSeconds(
                    WorkMetres(Candidate.Cut, Grid),
                    WorkMetres(Candidate.Fill, Grid),
                    HaulM);
                if (!WorthTheDrive(ExtraM, Candidate.LoadBcy, BowlBcy, SoloS))
                {
                    continue;
                }

                // The time test uses the straight gap. The cap uses every run whole_plan will cut.
                if ((SmallLoadRules.MaxBladeUpTransitM > 0.0)
                    && !BladeUpCap.CandidateRunsFit(Grid, PreviousCut, Candidate.Cut))
                {
                    continue;
                }

                Candidate.Used = true;
                Members.Add(Candidate);
                Load += Candidate.LoadBcy;
                EndX = Candidate.EndX;
                EndY = Candidate.EndY;
                PreviousCut = Candidate.Cut;
            }

            if ((Members.Count == 1) && (Seed.Source != null))
            {
                return new List<Pass> { Seed.Source };
            }

            Pass Built = Rebuild(Members, Grid, BowlBcy);
            if (Built != null)
            {
                return new List<Pass> { Built };
            }

            List<Pass> Fallback = new List<Pass>();
            foreach (Fragment Member in Members)
            {
                if (Member.Source != null)
                {
                    Fallback.Add(Member.Source);
                }
            }

            return Fallback;
        }

        /// <summary>
        /// Builds one pass from several fragments. Cut and fill are shaved until they match.
        /// </summary>
        /// <param name="Members">Fragments in the order they were added.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <returns>The pass, or null when either side is empty.</returns>
        private static Pass Rebuild
            (
            List<Fragment> Members,
            Grid Grid,
            Double BowlBcy
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Boolean Boundary = true;
            Boolean Stacked = false;
            Fragment Dominant = Members[0];
            Double Heading = Members[0].HeadingDeg;
            foreach (Fragment Member in Members)
            {
                Boundary = Boundary && Member.BoundaryRun;
                Stacked = Stacked || Member.StackedLifts;
                if (Member.LoadBcy > Dominant.LoadBcy)
                {
                    Dominant = Member;
                }
            }

            // Every cut is driven before any fill. Each side is one serpentine.
            List<Fragment> CutSweep = Serpentine(
                Members,
                Item => (Item.CentroidX, Item.CentroidY),
                Heading,
                Grid.GridSizeM);
            // Each fragment is a piece the packer chose. The count is taken before balance trims depth.
            List<Int32> CutPieceCounts = new List<Int32>();
            foreach (Fragment Member in CutSweep)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Piece =
                    SerpentineCells(Member.Cut, Grid, Heading);
                CutPieceCounts.Add(Piece.Count);
                Cut.AddRange(Piece);
            }

            List<Fragment> FillSweep = Serpentine(
                Members,
                Item => FillCentroid(Item, Grid),
                Heading,
                Grid.GridSizeM);
            foreach (Fragment Member in FillSweep)
            {
                Fill.AddRange(SerpentineCells(Member.Fill, Grid, Heading));
            }

            if ((Cut.Count == 0) || (Fill.Count == 0))
            {
                return null;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            ForceBalance(Cut, Fill, CutPer, FillPer, BowlBcy);
            if ((Cut.Count == 0) || (Fill.Count == 0))
            {
                return null;
            }

            Double Load = Volume(Cut, CutPer);
            // The serpentine is the drive order. BuildPass must not hop it back together.
            // The ends are saved first: BuildPass flips that list in place when the fill is nearer the start.
            (Int32 Bx, Int32 By) BeforeFirst = Cut[0].Cell;
            (Int32 Bx, Int32 By) BeforeLast = Cut[Cut.Count - 1].Cell;
            Int32 BeforeCount = Cut.Count;
            Pass Built = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                Load,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Built.Stage = Dominant.Stage;
            Built.MarkCutPieces(CutPieceCounts);
            if ((BeforeCount >= 2)
                && (Built.CutCells.Count == BeforeCount)
                && Built.CutCells[0].Cell.Equals(BeforeLast)
                && Built.CutCells[Built.CutCells.Count - 1].Cell.Equals(BeforeFirst)
                && !BeforeFirst.Equals(BeforeLast))
            {
                Built.ReverseCutPieces();
            }
            Built.RibbonOrder = Boundary;
            Built.StackedLifts = Stacked || CellsRepeat(Cut) || CellsRepeat(Fill);
            // The last fragment that still had a route is the one that last touched this soil.
            Int32 LastRoute = 0;
            foreach (Fragment Member in Members)
            {
                if (Member.Source != null)
                {
                    LastRoute = Member.OriginalIndex + 1;
                }
            }

            Built.LastTouchedRoute = LastRoute;
            Built.SoilSource = LastRoute > 0
                ? RouteSoilSource.Packing
                : RouteSoilSource.Leftover;
            BladeUpCap.NoteCutAssembly(Built, Grid, "leftover packer");
            if (Dominant.Source != null)
            {
                Built.CutHeadingDeg = Dominant.Source.CutHeadingDeg;
                Built.FillHeadingDeg = Dominant.Source.FillHeadingDeg;
            }

            return Built;
        }

        /// <summary>
        /// Writes the centroid and the end point of a fragment from its cut cells.
        /// </summary>
        /// <param name="Frag">Fragment to update.</param>
        /// <param name="Grid">Field grid.</param>
        private static void SetGeometry
            (
            Fragment Frag,
            Grid Grid
            )
        {
            (Double X, Double Y) Centroid = CentroidOf(Frag.Cut, Grid);
            Frag.CentroidX = Centroid.X;
            Frag.CentroidY = Centroid.Y;
            if (Frag.Cut.Count == 0)
            {
                Frag.EndX = Centroid.X;
                Frag.EndY = Centroid.Y;
                return;
            }

            (Int32 Bx, Int32 By) Last = Frag.Cut[Frag.Cut.Count - 1].Cell;
            (Double X, Double Y) End = Grid.CellCenterXy(Last.Bx, Last.By);
            Frag.EndX = End.X;
            Frag.EndY = End.Y;
        }

        /// <summary>
        /// Depth-weighted centroid of a cell list, in metres.
        /// </summary>
        /// <param name="Cells">Cells.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The centroid. Zero when the list is empty.</returns>
        private static (Double X, Double Y) CentroidOf
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Grid Grid
            )
        {
            Double Weight = 0.0;
            Double SumX = 0.0;
            Double SumY = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                (Double X, Double Y) Center = Grid.CellCenterXy(Entry.Cell.Bx, Entry.Cell.By);
                Double W = Math.Max(Entry.DepthM, BALANCE_TOLERANCE_BCY);
                SumX += Center.X * W;
                SumY += Center.Y * W;
                Weight += W;
            }

            if (Weight <= 0.0)
            {
                return (0.0, 0.0);
            }

            return (SumX / Weight, SumY / Weight);
        }

        /// <summary>
        /// Orders items as one serpentine: lanes across the heading, and along the
        /// heading inside a lane, reversing every other lane.
        /// </summary>
        /// <typeparam name="T">Item being ordered.</typeparam>
        /// <param name="Items">Items in any order.</param>
        /// <param name="Point">World point of an item.</param>
        /// <param name="HeadingDeg">Direction of the lanes, in degrees.</param>
        /// <param name="LaneM">Width of one lane, in metres.</param>
        /// <returns>The items in sweep order.</returns>
        private static List<T> Serpentine<T>
            (
            IReadOnlyList<T> Items,
            Func<T, (Double X, Double Y)> Point,
            Double HeadingDeg,
            Double LaneM
            )
        {
            List<T> Ordered = new List<T>();
            if ((Items == null) || (Items.Count == 0))
            {
                return Ordered;
            }

            if (Items.Count == 1)
            {
                Ordered.Add(Items[0]);
                return Ordered;
            }

            Double Lane = LaneM > 0.0 ? LaneM : 1.0;
            Double Radians = HeadingDeg * Math.PI / 180.0;
            Double Cos = Math.Cos(Radians);
            Double Sin = Math.Sin(Radians);
            List<(T Item, Double Along, Int32 Lane, Int32 Index)> Rows =
                new List<(T Item, Double Along, Int32 Lane, Int32 Index)>();
            List<Int32> LaneKeys = new List<Int32>();
            for (Int32 Index = 0; Index < Items.Count; Index += 1)
            {
                (Double X, Double Y) At = Point(Items[Index]);
                Double Along = (At.X * Cos) + (At.Y * Sin);
                Double Across = (-At.X * Sin) + (At.Y * Cos);
                Int32 LaneKey = (Int32)Math.Round(Across / Lane);
                Rows.Add((Items[Index], Along, LaneKey, Index));
                if (!LaneKeys.Contains(LaneKey))
                {
                    LaneKeys.Add(LaneKey);
                }
            }

            LaneKeys.Sort();
            for (Int32 LaneNumber = 0; LaneNumber < LaneKeys.Count; LaneNumber += 1)
            {
                Int32 Key = LaneKeys[LaneNumber];
                List<(T Item, Double Along, Int32 Lane, Int32 Index)> InLane =
                    new List<(T Item, Double Along, Int32 Lane, Int32 Index)>();
                foreach ((T Item, Double Along, Int32 Lane, Int32 Index) Row in Rows)
                {
                    if (Row.Lane == Key)
                    {
                        InLane.Add(Row);
                    }
                }

                Boolean Reverse = (LaneNumber % 2) == 1;
                InLane.Sort((Left, Right) =>
                {
                    Int32 Compare = Left.Along.CompareTo(Right.Along);
                    if (Reverse)
                    {
                        Compare = -Compare;
                    }

                    if (Compare != 0)
                    {
                        return Compare;
                    }

                    return Left.Index.CompareTo(Right.Index);
                });
                foreach ((T Item, Double Along, Int32 Lane, Int32 Index) Row in InLane)
                {
                    Ordered.Add(Row.Item);
                }
            }

            return Ordered;
        }

        /// <summary>
        /// Orders cells in one serpentine along a heading.
        /// </summary>
        /// <param name="Cells">Cells in any order.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="HeadingDeg">Direction of the lanes, in degrees.</param>
        /// <returns>The cells in sweep order.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> SerpentineCells
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Grid Grid,
            Double HeadingDeg
            )
        {
            return Serpentine(
                Cells,
                Entry => Grid.CellCenterXy(Entry.Cell.Bx, Entry.Cell.By),
                HeadingDeg,
                Grid.GridSizeM);
        }

        /// <summary>
        /// Direction from the first cell to the last, in degrees. Zero when the patch is one cell.
        /// </summary>
        /// <param name="Cells">Cells.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Heading in degrees, from 0 up to but not including 360.</returns>
        private static Double HeadingOfCells
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Grid Grid
            )
        {
            if ((Cells == null) || (Cells.Count < 2))
            {
                return 0.0;
            }

            (Double X, Double Y) Start = Grid.CellCenterXy(Cells[0].Cell.Bx, Cells[0].Cell.By);
            (Double X, Double Y) End = Grid.CellCenterXy(
                Cells[Cells.Count - 1].Cell.Bx,
                Cells[Cells.Count - 1].Cell.By);
            Double Dx = End.X - Start.X;
            Double Dy = End.Y - Start.Y;
            if (((Dx * Dx) + (Dy * Dy)) <= (BALANCE_TOLERANCE_BCY * BALANCE_TOLERANCE_BCY))
            {
                return 0.0;
            }

            Double Degrees = Math.Atan2(Dy, Dx) * 180.0 / Math.PI;
            if (Degrees < 0.0)
            {
                Degrees += 360.0;
            }

            return Degrees;
        }

        /// <summary>
        /// Blade-down length of a fragment. One cell is one grid step.
        /// </summary>
        /// <param name="Cells">Cells.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Metres.</returns>
        private static Double WorkMetres
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Grid Grid
            )
        {
            if ((Cells == null) || (Cells.Count == 0))
            {
                return 0.0;
            }

            return Math.Max(Cells.Count, 1) * Math.Max(Grid.GridSizeM, 0.0);
        }

        /// <summary>
        /// Straight haul from a fragment's cut end to its first fill cell.
        /// </summary>
        /// <param name="Frag">Fragment.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Metres. Zero when either side is empty.</returns>
        private static Double HaulToFill
            (
            Fragment Frag,
            Grid Grid
            )
        {
            if ((Frag.Cut.Count == 0) || (Frag.Fill.Count == 0))
            {
                return 0.0;
            }

            (Double X, Double Y) Fill = Grid.CellCenterXy(Frag.Fill[0].Cell.Bx, Frag.Fill[0].Cell.By);
            return Gap(Frag.EndX, Frag.EndY, Fill.X, Fill.Y);
        }

        /// <summary>
        /// Distance from a cut piece to the nearest fill that is still available.
        /// </summary>
        /// <param name="Piece">Cut piece.</param>
        /// <param name="FillLeft">Fill depth still available.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Metres. The reach stands in when no fill is left.</returns>
        private static Double NearestFillMetres
            (
            CutPiece Piece,
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft,
            Grid Grid
            )
        {
            Double Best = Double.MaxValue;
            foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Pair in FillLeft)
            {
                if (Pair.Value <= BALANCE_TOLERANCE_BCY)
                {
                    continue;
                }

                (Double X, Double Y) At = Grid.CellCenterXy(Pair.Key.Bx, Pair.Key.By);
                Double Dist = Gap(Piece.CentroidX, Piece.CentroidY, At.X, At.Y);
                if (Dist < Best)
                {
                    Best = Dist;
                }
            }

            if (Double.IsPositiveInfinity(Best) || (Best == Double.MaxValue))
            {
                return 0.0;
            }

            return Best;
        }

        /// <summary>
        /// Seconds to cut, haul, spread, and return a fragment on its own.
        /// </summary>
        /// <param name="CutM">Cut length in metres.</param>
        /// <param name="FillM">Fill length in metres.</param>
        /// <param name="HaulM">Haul from the cut to the fill, in metres. The return uses the same length.</param>
        /// <returns>Seconds.</returns>
        private static Double SoloTripSeconds
            (
            Double CutM,
            Double FillM,
            Double HaulM
            )
        {
            Double CutV = Math.Max(SmallLoadRules.CutSpeedMps, 0.01);
            Double FillV = Math.Max(SmallLoadRules.FillSpeedMps, 0.01);
            Double LoadedV = Math.Max(SmallLoadRules.LoadedSpeedMps, 0.01);
            Double ReturnV = Math.Max(SmallLoadRules.ReturnSpeedMps, 0.01);
            return (Math.Max(0.0, CutM) / CutV)
                + (Math.Max(0.0, HaulM) / LoadedV)
                + (Math.Max(0.0, FillM) / FillV)
                + (Math.Max(0.0, HaulM) / ReturnV)
                + TripOverheadSeconds();
        }

        /// <summary>
        /// Seconds a separate trip spends lining up and turning around, before it moves any soil.
        /// </summary>
        /// <returns>Seconds.</returns>
        private static Double TripOverheadSeconds
            (
            )
        {
            Double TurnV = Math.Max(SmallLoadRules.TurnSpeedMps, 0.01);
            Double RadiusM = SmallLoadRules.TurningRadiusM;
            // The trip pays the entry and the exit it will actually drive, plus the half-turn.
            // A 1 m entry and no exit is not priced as two equipment lengths.
            return (SmallLoadRules.EntryLineupM + SmallLoadRules.ExitStraightM + (Math.PI * RadiusM)) / TurnV;
        }

        /// <summary>
        /// True when the blade-up hop to a fragment is shorter than that fragment's
        /// share of the time a separate trip would take.
        /// </summary>
        /// <param name="ExtraM">Extra driving to include the fragment, in metres.</param>
        /// <param name="FragmentBcy">Volume the fragment adds.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="SoloSeconds">Time to haul the fragment on its own.</param>
        /// <returns>True when the fragment belongs on this trip.</returns>
        private static Boolean WorthTheDrive
            (
            Double ExtraM,
            Double FragmentBcy,
            Double BowlBcy,
            Double SoloSeconds
            )
        {
            if (!(BowlBcy > 0.0) || !(SoloSeconds > 0.0) || !(FragmentBcy > 0.0))
            {
                return false;
            }

            Double ExtraS = Math.Max(0.0, ExtraM) / Math.Max(SmallLoadRules.ReturnSpeedMps, 0.01);
            Double Allowance = (FragmentBcy / BowlBcy) * SoloSeconds;
            return ExtraS < Allowance;
        }

        /// <summary>
        /// World point of a fragment's fill. The cut centroid stands in when the fill is empty.
        /// </summary>
        /// <param name="Frag">Fragment.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>East and north, in metres.</returns>
        private static (Double X, Double Y) FillCentroid
            (
            Fragment Frag,
            Grid Grid
            )
        {
            if ((Frag.Fill == null) || (Frag.Fill.Count == 0))
            {
                return (Frag.CentroidX, Frag.CentroidY);
            }

            return CentroidOf(Frag.Fill, Grid);
        }

        /// <summary>
        /// Orders cells along a chain, starting at an end. A gap jumps to the nearest leftover cell.
        /// </summary>
        /// <param name="Cells">Cells in any order.</param>
        /// <returns>The same entries, walked as a run.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> ChainOrder
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Ordered =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            if (Cells.Count <= 1)
            {
                Ordered.AddRange(Cells);
                return Ordered;
            }

            Dictionary<(Int32 Bx, Int32 By), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> At =
                new Dictionary<(Int32 Bx, Int32 By), List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!At.TryGetValue(Entry.Cell, out List<((Int32 Bx, Int32 By) Cell, Double DepthM)> List))
                {
                    List = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                    At[Entry.Cell] = List;
                }

                List.Add(Entry);
            }

            (Int32 Bx, Int32 By) Start = default;
            Int32 Fewest = Int32.MaxValue;
            Boolean Any = false;
            foreach ((Int32 Bx, Int32 By) Cell in At.Keys)
            {
                Int32 Links = 0;
                foreach ((Int32 Dx, Int32 Dy) Step in OrthogonalSteps)
                {
                    if (At.ContainsKey((Cell.Bx + Step.Dx, Cell.By + Step.Dy)))
                    {
                        Links += 1;
                    }
                }

                if (!Any || (Links < Fewest))
                {
                    Any = true;
                    Fewest = Links;
                    Start = Cell;
                }
            }

            HashSet<(Int32 Bx, Int32 By)> Used = new HashSet<(Int32 Bx, Int32 By)>();
            (Int32 Bx, Int32 By) Current = Start;
            while (Used.Count < At.Count)
            {
                if (!Used.Add(Current))
                {
                    break;
                }

                Ordered.AddRange(At[Current]);
                (Int32 Bx, Int32 By)? Next = null;
                foreach ((Int32 Dx, Int32 Dy) Step in OrthogonalSteps)
                {
                    (Int32 Bx, Int32 By) Neighbor = (Current.Bx + Step.Dx, Current.By + Step.Dy);
                    if (At.ContainsKey(Neighbor) && !Used.Contains(Neighbor))
                    {
                        Next = Neighbor;
                        break;
                    }
                }

                if (!Next.HasValue)
                {
                    Double Best = Double.MaxValue;
                    foreach ((Int32 Bx, Int32 By) Cell in At.Keys)
                    {
                        if (Used.Contains(Cell))
                        {
                            continue;
                        }

                        Double Dist = Math.Abs(Cell.Bx - Current.Bx) + Math.Abs(Cell.By - Current.By);
                        if (Dist < Best)
                        {
                            Best = Dist;
                            Next = Cell;
                        }
                    }
                }

                if (!Next.HasValue)
                {
                    break;
                }

                Current = Next.Value;
            }

            if (Ordered.Count < Cells.Count)
            {
                HashSet<(Int32 Bx, Int32 By)> Seen = new HashSet<(Int32 Bx, Int32 By)>();
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Ordered)
                {
                    Seen.Add(Entry.Cell);
                }

                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
                {
                    if (!Seen.Contains(Entry.Cell))
                    {
                        Ordered.Add(Entry);
                    }
                }
            }

            return Ordered;
        }

        /// <summary>
        /// Straight distance between two points in metres.
        /// </summary>
        /// <param name="Ax">East of the first point.</param>
        /// <param name="Ay">North of the first point.</param>
        /// <param name="Bx">East of the second point.</param>
        /// <param name="By">North of the second point.</param>
        /// <returns>Metres.</returns>
        private static Double Gap
            (
            Double Ax,
            Double Ay,
            Double Bx,
            Double By
            )
        {
            Double Dx = Bx - Ax;
            Double Dy = By - Ay;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>
        /// Bank cubic yards in a cell list.
        /// </summary>
        /// <param name="Cells">Cells and depths.</param>
        /// <param name="Per">Bank cubic yards per metre of depth.</param>
        /// <returns>The volume.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double Per
            )
        {
            Double Total = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Total += Entry.DepthM * Per;
            }

            return Total;
        }

        /// <summary>
        /// Reduces depth from the end of the list until the volume is the target.
        /// </summary>
        /// <param name="Cells">Cells. Entries may be removed or thinned.</param>
        /// <param name="Per">Bank cubic yards per metre of depth.</param>
        /// <param name="KeepBcy">Volume to keep.</param>
        private static void ShaveTo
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
            for (Int32 Index = Cells.Count - 1; (Index >= 0) && (Extra > BALANCE_TOLERANCE_BCY); Index -= 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                // A pad cell has no volume. Shaving must not delete the blade-down run around it.
                if (Entry.DepthM <= BALANCE_TOLERANCE_BCY)
                {
                    continue;
                }

                Double CellBcy = Entry.DepthM * Per;
                if (CellBcy <= (Extra + BALANCE_TOLERANCE_BCY))
                {
                    Extra -= CellBcy;
                    Cells.RemoveAt(Index);
                    continue;
                }

                Double DropM = Extra / Per;
                Cells[Index] = (Entry.Cell, Entry.DepthM - DropM);
                Extra = 0.0;
            }
        }

        /// <summary>
        /// Shaves the larger side until cut and fill match and neither exceeds the bowl.
        /// </summary>
        /// <param name="Cut">Cut cells.</param>
        /// <param name="Fill">Fill cells.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="FillPer">Fill bank cubic yards per metre.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        private static void ForceBalance
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Double CutPer,
            Double FillPer,
            Double BowlBcy
            )
        {
            Double CutBcy = Volume(Cut, CutPer);
            Double FillBcy = Volume(Fill, FillPer);
            Double Target = Math.Min(CutBcy, FillBcy);
            if (Target > BowlBcy)
            {
                Target = BowlBcy;
            }

            ShaveTo(Cut, CutPer, Target);
            ShaveTo(Fill, FillPer, Target);
            CutBcy = Volume(Cut, CutPer);
            FillBcy = Volume(Fill, FillPer);
            Target = Math.Min(CutBcy, FillBcy);
            if (CutBcy > (Target + BALANCE_TOLERANCE_BCY))
            {
                ShaveTo(Cut, CutPer, Target);
            }

            if (FillBcy > (Target + BALANCE_TOLERANCE_BCY))
            {
                ShaveTo(Fill, FillPer, Target);
            }
        }

        /// <summary>
        /// True when one cell is listed more than once.
        /// </summary>
        /// <param name="Cells">Cut or fill cells.</param>
        /// <returns>True when a cell repeats.</returns>
        private static Boolean CellsRepeat
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Seen = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!Seen.Add(Entry.Cell))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Splits the cut grid into bowl-sized pieces. Touching boundary cells are one run.
        /// </summary>
        /// <param name="CutDepth">Cut depth by cell.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <returns>The pieces, each no larger than the bowl.</returns>
        private static List<CutPiece> BuildPieces
            (
            Dictionary<(Int32 Bx, Int32 By), Double> CutDepth,
            Grid Grid,
            Double BowlBcy,
            Double CutPer
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Pending = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Pair in CutDepth)
            {
                if (Pair.Value > BALANCE_TOLERANCE_BCY)
                {
                    Pending.Add(Pair.Key);
                }
            }

            List<CutPiece> Pieces = new List<CutPiece>();
            while (Pending.Count > 0)
            {
                (Int32 Bx, Int32 By) Start = default;
                foreach ((Int32 Bx, Int32 By) Cell in Pending)
                {
                    Start = Cell;
                    break;
                }

                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Component =
                    new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                Queue<(Int32 Bx, Int32 By)> Queue = new Queue<(Int32 Bx, Int32 By)>();
                Queue.Enqueue(Start);
                Pending.Remove(Start);
                Boolean Boundary = true;
                while (Queue.Count > 0)
                {
                    (Int32 Bx, Int32 By) Cell = Queue.Dequeue();
                    Component.Add((Cell, CutDepth[Cell]));
                    if (!IsBoundaryCell(Grid, Cell.Bx, Cell.By))
                    {
                        Boundary = false;
                    }

                    foreach ((Int32 Dx, Int32 Dy) Step in OrthogonalSteps)
                    {
                        (Int32 Bx, Int32 By) Neighbor = (Cell.Bx + Step.Dx, Cell.By + Step.Dy);
                        if (!Pending.Contains(Neighbor))
                        {
                            continue;
                        }

                        Pending.Remove(Neighbor);
                        Queue.Enqueue(Neighbor);
                    }
                }

                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Ordered = ChainOrder(Component);
                AddSplitPieces(Ordered, Boundary, CutPer, BowlBcy, Grid, Pieces);
            }

            return Pieces;
        }

        /// <summary>
        /// Splits an ordered run into pieces that each fit in the bowl.
        /// </summary>
        /// <param name="Ordered">Cells in drive order.</param>
        /// <param name="Boundary">True when the run is on the field boundary.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Pieces">Pieces being filled.</param>
        private static void AddSplitPieces
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Ordered,
            Boolean Boundary,
            Double CutPer,
            Double BowlBcy,
            Grid Grid,
            List<CutPiece> Pieces
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Current =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Double Load = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Ordered)
            {
                Double LeftM = Entry.DepthM;
                while (LeftM > BALANCE_TOLERANCE_BCY)
                {
                    Double Room = BowlBcy - Load;
                    if ((Current.Count > 0) && (Room <= BALANCE_TOLERANCE_BCY))
                    {
                        Pieces.Add(MakePiece(Current, Boundary, Load, Grid));
                        Current = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                        Load = 0.0;
                        continue;
                    }

                    Double TakeM = LeftM;
                    Double TakeBcy = TakeM * CutPer;
                    if (TakeBcy > (Room + BALANCE_TOLERANCE_BCY))
                    {
                        TakeM = Room / CutPer;
                        TakeBcy = Room;
                    }

                    if (TakeM <= BALANCE_TOLERANCE_BCY)
                    {
                        Pieces.Add(MakePiece(Current, Boundary, Load, Grid));
                        Current = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                        Load = 0.0;
                        continue;
                    }

                    Current.Add((Entry.Cell, TakeM));
                    Load += TakeBcy;
                    LeftM -= TakeM;
                    if (Load >= (BowlBcy - BALANCE_TOLERANCE_BCY))
                    {
                        Pieces.Add(MakePiece(Current, Boundary, Load, Grid));
                        Current = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                        Load = 0.0;
                    }
                }
            }

            if (Current.Count > 0)
            {
                Pieces.Add(MakePiece(Current, Boundary, Load, Grid));
            }
        }

        /// <summary>
        /// Builds one cut piece and its centroid.
        /// </summary>
        /// <param name="Cells">Cut cells. Copied.</param>
        /// <param name="Boundary">True when the piece is a boundary run.</param>
        /// <param name="LoadBcy">Cut volume.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The piece.</returns>
        private static CutPiece MakePiece
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Boolean Boundary,
            Double LoadBcy,
            Grid Grid
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Copy =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Cells);
            (Double X, Double Y) Centroid = CentroidOf(Copy, Grid);
            (Int32 Bx, Int32 By) Last = Copy[Copy.Count - 1].Cell;
            (Double X, Double Y) End = Grid.CellCenterXy(Last.Bx, Last.By);
            return new CutPiece
            {
                Cells = Copy,
                BoundaryRun = Boundary,
                LoadBcy = LoadBcy,
                CentroidX = Centroid.X,
                CentroidY = Centroid.Y,
                EndX = End.X,
                EndY = End.Y,
                HeadingDeg = HeadingOfCells(Copy, Grid),
            };
        }

        /// <summary>
        /// Adds pieces in serpentine order until the bowl can carry, the fragment
        /// cap is hit, or the extra drive is not worth a separate trip.
        /// </summary>
        /// <param name="Seed">Piece the trip starts from. Marked used.</param>
        /// <param name="Pieces">Every piece.</param>
        /// <param name="FillLeft">Fill still available, used only to price a separate trip.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="ReachM">Reach in metres.</param>
        /// <returns>The pieces on this trip, in sweep order.</returns>
        private static List<CutPiece> GatherPieces
            (
            CutPiece Seed,
            List<CutPiece> Pieces,
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft,
            Grid Grid,
            Double BowlBcy,
            Double ReachM
            )
        {
            List<CutPiece> Group = new List<CutPiece>();
            Group.Add(Seed);
            Seed.Used = true;
            Double Load = Seed.LoadBcy;
            Double EndX = Seed.EndX;
            Double EndY = Seed.EndY;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PreviousCells = Seed.Cells;
            Double Carry = SmallLoadRules.CARRY_LOAD_FRACTION * BowlBcy;
            Int32 FragmentCap = Math.Max(1, SmallLoadRules.MaxFragmentsPerTrip);
            Double Heading = Seed.HeadingDeg;
            List<CutPiece> Sweep = Serpentine(
                Pieces,
                Item => (Item.CentroidX, Item.CentroidY),
                Heading,
                Grid.GridSizeM);
            foreach (CutPiece Candidate in Sweep)
            {
                if (Group.Count >= FragmentCap)
                {
                    break;
                }

                if (Load >= Carry)
                {
                    break;
                }

                if (Candidate.Used || ReferenceEquals(Candidate, Seed))
                {
                    continue;
                }

                if ((Load + Candidate.LoadBcy) > (BowlBcy + BALANCE_TOLERANCE_BCY))
                {
                    continue;
                }

                Double FromSeed = Gap(Seed.CentroidX, Seed.CentroidY, Candidate.CentroidX, Candidate.CentroidY);
                if (FromSeed > ReachM)
                {
                    continue;
                }

                Double ExtraM = Gap(EndX, EndY, Candidate.CentroidX, Candidate.CentroidY);
                Double HaulM = NearestFillMetres(Candidate, FillLeft, Grid);
                Double WorkM = WorkMetres(Candidate.Cells, Grid);
                Double SoloS = SoloTripSeconds(WorkM, WorkM, HaulM);
                if (!WorthTheDrive(ExtraM, Candidate.LoadBcy, BowlBcy, SoloS))
                {
                    continue;
                }

                // The time test uses the straight gap. The cap uses every run whole_plan will cut.
                if ((SmallLoadRules.MaxBladeUpTransitM > 0.0)
                    && !BladeUpCap.CandidateRunsFit(Grid, PreviousCells, Candidate.Cells))
                {
                    continue;
                }

                Candidate.Used = true;
                Group.Add(Candidate);
                Load += Candidate.LoadBcy;
                EndX = Candidate.EndX;
                EndY = Candidate.EndY;
                PreviousCells = Candidate.Cells;
            }

            return Group;
        }

        /// <summary>
        /// Pairs one group of cut pieces with the nearest remaining fill and builds the pass.
        /// </summary>
        /// <param name="Group">Cut pieces on this trip.</param>
        /// <param name="FillLeft">Fill depth still available. Reduced by what this trip takes.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BowlBcy">Bowl capacity.</param>
        /// <param name="ReachM">How far a fragment may sit from the trip. A longer haul has to earn its keep.</param>
        /// <param name="CutPer">Cut bank cubic yards per metre.</param>
        /// <param name="FillPer">Fill bank cubic yards per metre.</param>
        /// <returns>The pass, or null when fill cannot match any of the cut.</returns>
        private static Pass BuildCellTrip
            (
            List<CutPiece> Group,
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft,
            Grid Grid,
            Double BowlBcy,
            Double ReachM,
            Double CutPer,
            Double FillPer
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Boolean Boundary = true;
            Double Heading = Group.Count == 0 ? 0.0 : Group[0].HeadingDeg;
            List<CutPiece> Sweep = Serpentine(
                Group,
                Item => (Item.CentroidX, Item.CentroidY),
                Heading,
                Grid.GridSizeM);
            // Each fragment is a piece the packer chose. The count is taken before a shave drops cells.
            List<Int32> CutPieceCounts = new List<Int32>();
            foreach (CutPiece Piece in Sweep)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PieceCells =
                    SerpentineCells(Piece.Cells, Grid, Heading);
                CutPieceCounts.Add(PieceCells.Count);
                Cut.AddRange(PieceCells);
                Boundary = Boundary && Piece.BoundaryRun;
            }

            if (Cut.Count == 0)
            {
                return null;
            }

            Double CutBcy = Volume(Cut, CutPer);
            if (CutBcy > BowlBcy)
            {
                ShaveTo(Cut, CutPer, BowlBcy);
                CutBcy = Volume(Cut, CutPer);
            }

            (Double X, Double Y) Centroid = CentroidOf(Cut, Grid);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = TakeFill(
                FillLeft,
                CutBcy,
                FillPer,
                Centroid.X,
                Centroid.Y,
                Grid);
            if (Fill.Count == 0)
            {
                return null;
            }

            Double LoadNow = Volume(Cut, CutPer);
            (Double X, Double Y) CutEnd = Grid.CellCenterXy(
                Cut[Cut.Count - 1].Cell.Bx,
                Cut[Cut.Count - 1].Cell.By);
            (Double X, Double Y) FillAt = CentroidOf(Fill, Grid);
            Double HaulM = Gap(CutEnd.X, CutEnd.Y, FillAt.X, FillAt.Y);
            Double SoloS = SoloTripSeconds(
                WorkMetres(Cut, Grid),
                WorkMetres(Fill, Grid),
                HaulM);
            // A fill beyond reach is a separate haul. Skip it when that drive costs more than the soil.
            if ((HaulM > ReachM) && !WorthTheDrive(HaulM, LoadNow, BowlBcy, SoloS))
            {
                RefundFill(FillLeft, Fill);
                return null;
            }

            ForceBalance(Cut, Fill, CutPer, FillPer, BowlBcy);
            if ((Cut.Count == 0) || (Fill.Count == 0))
            {
                // TakeFill already spent this fill. Put it back so a later trip can use it.
                RefundFill(FillLeft, Fill);
                return null;
            }

            Double Load = Volume(Cut, CutPer);
            // Fill follows the same sweep, after every cut cell.
            Fill = SerpentineCells(Fill, Grid, Heading);
            (Int32 Bx, Int32 By) BeforeFirst = Cut[0].Cell;
            (Int32 Bx, Int32 By) BeforeLast = Cut[Cut.Count - 1].Cell;
            Int32 BeforeCount = Cut.Count;
            Pass Built = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                Load,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Built.MarkCutPieces(CutPieceCounts);
            if ((BeforeCount >= 2)
                && (Built.CutCells.Count == BeforeCount)
                && Built.CutCells[0].Cell.Equals(BeforeLast)
                && Built.CutCells[Built.CutCells.Count - 1].Cell.Equals(BeforeFirst)
                && !BeforeFirst.Equals(BeforeLast))
            {
                Built.ReverseCutPieces();
            }

            Built.Stage = HaulStage.Flow;
            Built.RibbonOrder = Boundary;
            Built.StackedLifts = CellsRepeat(Cut) || CellsRepeat(Fill);
            Built.SoilSource = RouteSoilSource.Cleanup;
            BladeUpCap.NoteCutAssembly(Built, Grid, "leftover packer");
            return Built;
        }

        /// <summary>
        /// Puts fill a failed trip took back into the pool.
        /// </summary>
        /// <param name="FillLeft">Fill depth still available.</param>
        /// <param name="Taken">Fill the failed trip had removed.</param>
        private static void RefundFill
            (
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Taken
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Taken)
            {
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                FillLeft.TryGetValue(Entry.Cell, out Double Have);
                FillLeft[Entry.Cell] = Have + Entry.DepthM;
            }
        }

        /// <summary>
        /// Takes the nearest remaining fill until the volume matches the cut, or the fill runs out.
        /// </summary>
        /// <param name="FillLeft">Fill depth still available. Reduced in place.</param>
        /// <param name="NeedBcy">Fill volume to take.</param>
        /// <param name="FillPer">Fill bank cubic yards per metre.</param>
        /// <param name="CentroidX">East of the cut, in metres.</param>
        /// <param name="CentroidY">North of the cut, in metres.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The fill cells taken.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> TakeFill
            (
            Dictionary<(Int32 Bx, Int32 By), Double> FillLeft,
            Double NeedBcy,
            Double FillPer,
            Double CentroidX,
            Double CentroidY,
            Grid Grid
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Taken =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            while (NeedBcy > BALANCE_TOLERANCE_BCY)
            {
                (Int32 Bx, Int32 By)? Best = null;
                Double BestD = Double.MaxValue;
                foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Pair in FillLeft)
                {
                    if (Pair.Value <= BALANCE_TOLERANCE_BCY)
                    {
                        continue;
                    }

                    (Double X, Double Y) Center = Grid.CellCenterXy(Pair.Key.Bx, Pair.Key.By);
                    Double Dx = Center.X - CentroidX;
                    Double Dy = Center.Y - CentroidY;
                    Double Dist = (Dx * Dx) + (Dy * Dy);
                    if (Dist < BestD)
                    {
                        BestD = Dist;
                        Best = Pair.Key;
                    }
                }

                if (!Best.HasValue)
                {
                    break;
                }

                Double HaveM = FillLeft[Best.Value];
                Double HaveBcy = HaveM * FillPer;
                Double TakeBcy = Math.Min(NeedBcy, HaveBcy);
                Double TakeM = TakeBcy / FillPer;
                Taken.Add((Best.Value, TakeM));
                Double LeftM = HaveM - TakeM;
                if (LeftM <= BALANCE_TOLERANCE_BCY)
                {
                    FillLeft.Remove(Best.Value);
                }
                else
                {
                    FillLeft[Best.Value] = LeftM;
                }

                NeedBcy -= TakeBcy;
            }

            return Taken;
        }

        /// <summary>
        /// Sums depth by cell.
        /// </summary>
        /// <param name="Cells">Cell depths. Repeats are added.</param>
        /// <returns>Depth by cell.</returns>
        private static Dictionary<(Int32 Bx, Int32 By), Double> Aggregate
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Output =
                new Dictionary<(Int32 Bx, Int32 By), Double>();
            if (Cells == null)
            {
                return Output;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                Output.TryGetValue(Entry.Cell, out Double Existing);
                Output[Entry.Cell] = Existing + Entry.DepthM;
            }

            return Output;
        }

        /// <summary>
        /// Depth from a dictionary as a cell list.
        /// </summary>
        /// <param name="Depth">Depth by cell.</param>
        /// <returns>One entry per cell that still holds depth.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> EntriesOf
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Depth
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Output =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Pair in Depth)
            {
                if (Pair.Value > BALANCE_TOLERANCE_BCY)
                {
                    Output.Add((Pair.Key, Pair.Value));
                }
            }

            return Output;
        }

        /// <summary>
        /// Depth that the passes did not take.
        /// </summary>
        /// <param name="Original">Depth that was offered.</param>
        /// <param name="Passes">Trips that were built.</param>
        /// <param name="Cut">True reads cut cells. False reads fill cells.</param>
        /// <returns>The leftover depth.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Remainder
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Original,
            List<Pass> Passes,
            Boolean Cut
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Left =
                new Dictionary<(Int32 Bx, Int32 By), Double>(Original);
            foreach (Pass Pass in Passes)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                    Cut ? Pass.CutCells : Pass.FillCells;
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
                {
                    if (!Left.TryGetValue(Entry.Cell, out Double Have))
                    {
                        continue;
                    }

                    Double Next = Have - Entry.DepthM;
                    if (Next <= BALANCE_TOLERANCE_BCY)
                    {
                        Left.Remove(Entry.Cell);
                    }
                    else
                    {
                        Left[Entry.Cell] = Next;
                    }
                }
            }

            return EntriesOf(Left);
        }
    }
}

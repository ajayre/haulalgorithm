using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Decides whether one more detached cut piece may join a bowl that is still being grown.
    /// The priced hop is the exit straight, connector, and lineup the lifecycle will drive.
    /// There is no second estimate. A cap of zero accepts every piece. This type never
    /// rewrites a haul after it has been built.
    /// </summary>
    internal static class BladeUpCap
    {
        /// <summary>A heading shorter than this is treated as unknown.</summary>
        private const Double HEADING_EPSILON = 1e-9;

        /// <summary>
        /// True when this one hop can be driven without passing the cap.
        /// Earlier hops on the same haul do not add up: the tractor is limited between
        /// one cut piece and the next, not on the sum of every hop.
        /// A cap of zero, or a run with no scope, accepts the piece and does not count a decline.
        /// </summary>
        /// <param name="UsedM">
        /// Blade-up already accepted on this haul, in metres. Kept so callers can pass the
        /// running total. The decision does not add it, because the cap is one hop.
        /// </param>
        /// <param name="GapM">Driven blade-up to reach the piece being considered, in metres.</param>
        /// <param name="CountDecline">
        /// True when a refusal is a piece left off a haul. A volume probe passes false so it does not count.
        /// </param>
        /// <param name="StraightM">
        /// Straight distance to that piece, in metres. Only the detour limit reads it. The default is never a detour.
        /// </param>
        /// <returns>True when the piece may be added.</returns>
        internal static Boolean Allows
            (
            Double UsedM,
            Double GapM,
            Boolean CountDecline = true,
            Double StraightM = Double.PositiveInfinity
            )
        {
            Double CapM = SmallLoadRules.MaxBladeUpTransitM;
            // One hop. Earlier hops stay on the haul; they do not consume this piece's allowance.
            Double HopM = GapM > 0.0 ? GapM : 0.0;
            // Off is unlimited. The caller adds the piece exactly as it does today.
            Boolean UnderCap = !(CapM > 0.0) || (HopM <= (CapM + 1e-6));
            if (UnderCap && !IsLongDetour(HopM, StraightM))
            {
                return true;
            }

            // The piece stays on the grid for another haul. The haul already grown is not split.
            if (CountDecline)
            {
                SmallLoadRules.AddDeclinedPiece();
            }

            return false;
        }

        /// <summary>
        /// True when the drive to the next piece is far longer than the piece is away.
        /// Two lineups and a half turn are always allowed, or no nearby piece could ever join.
        /// </summary>
        /// <param name="HopM">Driven distance in metres.</param>
        /// <param name="StraightM">Straight distance in metres.</param>
        /// <returns>True when the detour limit refuses the hop.</returns>
        private static Boolean IsLongDetour
            (
            Double HopM,
            Double StraightM
            )
        {
            Double Ratio = SmallLoadRules.MaxLoadedDetourRatio;
            if (!(Ratio > 0.0))
            {
                return false;
            }

            Double AlwaysM = SmallLoadRules.EntryLineupM + SmallLoadRules.ExitStraightM
                + (Math.PI * SmallLoadRules.TurningRadiusM);
            return HopM > (Math.Max(AlwaysM, Ratio * Math.Max(StraightM, 0.0)) + 1e-6);
        }

        /// <summary>Straight distance from the end of one run to the start of the next.</summary>
        /// <param name="From">Run being left.</param>
        /// <param name="To">Run being entered.</param>
        /// <returns>Metres.</returns>
        private static Double Straight
            (
            RunSequencer.SequencedRun From,
            RunSequencer.SequencedRun To
            )
        {
            Double Dx = To.Run.StartXy.X - From.Run.EndXy.X;
            Double Dy = To.Run.StartXy.Y - From.Run.EndXy.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>Straight distance between the last cell of one piece and the first cell of the next.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="FromCells">Piece being left.</param>
        /// <param name="ToCells">Piece being entered.</param>
        /// <returns>Metres. Zero when either piece is empty.</returns>
        internal static Double StraightBetweenCells
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> FromCells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> ToCells
            )
        {
            if ((FromCells.Count == 0) || (ToCells.Count == 0))
            {
                return 0.0;
            }

            (Double X, Double Y) From = Grid.CellCenterXy(
                FromCells[FromCells.Count - 1].Cell.Bx, FromCells[FromCells.Count - 1].Cell.By);
            (Double X, Double Y) To = Grid.CellCenterXy(ToCells[0].Cell.Bx, ToCells[0].Cell.By);
            Double Dx = To.X - From.X;
            Double Dy = To.Y - From.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>
        /// Driven blade-up from the end of one cut piece to the start of the next.
        /// The exit straight, the forward connector, and the entry straight are included.
        /// That is the path the lifecycle drives with the blade up.
        /// </summary>
        /// <param name="Grid">Field grid. Cell centres are the piece ends.</param>
        /// <param name="FromCells">The piece already on the haul, in drive order.</param>
        /// <param name="ToCells">The piece being considered, in drive order.</param>
        /// <returns>Metres. Zero when either piece has no cells.</returns>
        internal static Double DrivenBetweenCells
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> FromCells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> ToCells
            )
        {
            if ((Grid == null) || (FromCells == null) || (ToCells == null)
                || (FromCells.Count == 0) || (ToCells.Count == 0))
            {
                return 0.0;
            }

            (Double X, Double Y) From = Grid.CellCenterXy(
                FromCells[FromCells.Count - 1].Cell.Bx,
                FromCells[FromCells.Count - 1].Cell.By);
            (Double X, Double Y) To = Grid.CellCenterXy(
                ToCells[0].Cell.Bx,
                ToCells[0].Cell.By);
            // The lifecycle splits each piece into runs, then joins the last run of this
            // piece to the first run of the next. Price that join, not a chord between the cells.
            Double BladeM = SmallLoadRules.BladeWidthM;
            Double CircleFt = SmallLoadRules.TurningRadiusM
                / (Constants.HALF_SCALE * Constants.FEET_TO_METERS);
            CoveragePlanner.PlanResult FromPlan = CoveragePlanner.PlanRibbon(
                CopyCells(FromCells),
                Grid,
                BladeM,
                CircleFt);
            CoveragePlanner.PlanResult ToPlan = CoveragePlanner.PlanRibbon(
                CopyCells(ToCells),
                Grid,
                BladeM,
                CircleFt);
            if ((FromPlan.Runs.Count == 0) || (ToPlan.Runs.Count == 0))
            {
                return 0.0;
            }

            Double SpacingM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
            Double LineupM = SmallLoadRules.EquipmentLengthM;
            RunSequencer.SequencedRun Previous = GuidancePlanner.PrepareCutRun(
                FromPlan.Runs[FromPlan.Runs.Count - 1],
                SpacingM,
                Grid,
                LineupM);
            RunSequencer.SequencedRun Next = GuidancePlanner.PrepareCutRun(
                ToPlan.Runs[0],
                SpacingM,
                Grid,
                LineupM);
            return LifecyclePlanner.MeasureCutHop(
                Previous,
                Next,
                null,
                SmallLoadRules.TurningRadiusM,
                SpacingM,
                Grid).Metres;
        }

        /// <summary>
        /// The runs of one piece that the cap keeps, and the runs it leaves on the grid.
        /// </summary>
        internal sealed class RunSplit
        {
            /// <summary>
            /// Initializes a split.
            /// </summary>
            /// <param name="Kept">Cells of the runs that stay on this haul, in drive order.</param>
            /// <param name="Declined">Cells of the runs that stay on the grid.</param>
            /// <param name="First">Prepared first kept run. Null when nothing was kept.</param>
            /// <param name="Last">Prepared last kept run. Null when nothing was kept.</param>
            public RunSplit
                (
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Kept,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Declined,
                RunSequencer.SequencedRun? First,
                RunSequencer.SequencedRun? Last
                )
            {
                this.Kept = Kept;
                this.Declined = Declined;
                this.First = First;
                this.Last = Last;
            }

            /// <summary>Gets the cells that stay on this haul, in drive order.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Kept { get; }

            /// <summary>Gets the cells that stay on the grid for a later haul.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Declined { get; }

            /// <summary>Gets the prepared first kept run. Null when nothing was kept.</summary>
            public RunSequencer.SequencedRun? First { get; }

            /// <summary>Gets the prepared last kept run. Null when nothing was kept.</summary>
            public RunSequencer.SequencedRun? Last { get; }
        }

        /// <summary>
        /// Breaks the first piece of a haul into the cut runs whole_plan will make,
        /// and keeps every run whose lifecycle hop from the previous kept run is within the cap.
        /// The first run is always kept. A cap of zero keeps every cell and counts no decline.
        /// </summary>
        /// <param name="Grid">Field the runs are planned on.</param>
        /// <param name="Cells">The piece, in the drive order whole_plan will see.</param>
        /// <param name="Ribbon">
        /// True when whole_plan will call <see cref="CoveragePlanner.PlanRibbon"/>.
        /// False when it will call <see cref="CoveragePlanner.Plan"/>.
        /// </param>
        /// <param name="OrientEndXy">
        /// Fill anchor passed to <see cref="CoveragePlanner.Plan"/>. Ignored for a ribbon.
        /// </param>
        /// <returns>The kept cells and the cells that go back on the grid.</returns>
        internal static RunSplit SplitFirstPiece
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Boolean Ribbon,
            (Double X, Double Y)? OrientEndXy
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> All = CopyCells(Cells);
            if (!SmallLoadRules.HopLimitIsOn || (All.Count == 0))
            {
                return new RunSplit(
                    All,
                    new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                    null,
                    null);
            }

            CoveragePlanner.PlanResult Plan = PlanPiece(All, Grid, Ribbon, OrientEndXy);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Kept =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Declined =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            // Cells the builder itself left out are not a cap refusal. They still go back.
            Declined.AddRange(Plan.OmittedCells);
            Declined.AddRange(Plan.ShortRunOmittedCells);
            if (Plan.Runs.Count == 0)
            {
                // No run to price. Putting the cells back would drop soil the builder could not see.
                return new RunSplit(All, new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(), null, null);
            }

            RunSequencer.SequencedRun? Previous = null;
            RunSequencer.SequencedRun? First = null;
            foreach (CoveragePlanner.Run Run in Plan.Runs)
            {
                RunSequencer.SequencedRun Prepared = Prepare(Run, Grid);
                if (Previous == null)
                {
                    // The haul has to start somewhere. This run is that start.
                    Kept.AddRange(Run.Cells);
                    Previous = Prepared;
                    First = Prepared;
                    continue;
                }

                Double HopM = LifecyclePlanner.MeasureCutHop(
                    Previous,
                    Prepared,
                    null,
                    SmallLoadRules.TurningRadiusM,
                    Spacing(Grid),
                    Grid).Metres;
                if (!Allows(0.0, HopM, StraightM: Straight(Previous, Prepared)))
                {
                    // The run stays on the grid. The next run is priced from the last one we kept.
                    Declined.AddRange(Run.Cells);
                    continue;
                }

                Kept.AddRange(Run.Cells);
                Previous = Prepared;
            }

            ReturnUnclaimed(All, Kept, Declined);
            return new RunSplit(Kept, Declined, First, Previous);
        }

        /// <summary>
        /// Keeps the longest prefix of a candidate piece that can be driven in front of a haul
        /// and still reach that haul's first run within the cap. A prefix that cannot reach it
        /// is refused. Each refused run is counted the same way a refused piece is counted.
        /// </summary>
        /// <param name="Grid">Field the runs are planned on.</param>
        /// <param name="Cells">The candidate piece, in drive order. It will be prepended.</param>
        /// <param name="JoinTo">Prepared first run of the haul the candidate has to reach.</param>
        /// <returns>The prefix that joins, and the runs that stay on the grid.</returns>
        internal static RunSplit PrefixThatJoins
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            RunSequencer.SequencedRun JoinTo
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> All = CopyCells(Cells);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Empty =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            if ((All.Count == 0) || (JoinTo == null))
            {
                return new RunSplit(Empty, All, null, null);
            }

            // A top-up strip is a ribbon. whole_plan plans it with the haul, in this order.
            CoveragePlanner.PlanResult Plan = PlanPiece(All, Grid, Ribbon: true, null);
            if (Plan.Runs.Count == 0)
            {
                // The builder kept nothing we can price. The piece stays off this haul.
                if (All.Count > 0)
                {
                    SmallLoadRules.AddDeclinedPiece();
                }

                return new RunSplit(Empty, All, null, null);
            }

            List<RunSequencer.SequencedRun> Prepared = new List<RunSequencer.SequencedRun>(Plan.Runs.Count);
            foreach (CoveragePlanner.Run Run in Plan.Runs)
            {
                Prepared.Add(Prepare(Run, Grid));
            }

            Int32 Best = 0;
            for (Int32 Count = 1; Count <= Prepared.Count; Count += 1)
            {
                Boolean Fits = true;
                for (Int32 Index = 1; Index < Count; Index += 1)
                {
                    Double BetweenM = LifecyclePlanner.MeasureCutHop(
                        Prepared[Index - 1],
                        Prepared[Index],
                        null,
                        SmallLoadRules.TurningRadiusM,
                        Spacing(Grid),
                        Grid).Metres;
                    // The search must not count. The refused tail is counted once, below.
                    if (!Allows(0.0, BetweenM, StraightM: Straight(Prepared[Index - 1], Prepared[Index]), CountDecline: false))
                    {
                        Fits = false;
                        break;
                    }
                }

                if (Fits)
                {
                    Double JoinM = LifecyclePlanner.MeasureCutHop(
                        Prepared[Count - 1],
                        JoinTo,
                        null,
                        SmallLoadRules.TurningRadiusM,
                        Spacing(Grid),
                        Grid).Metres;
                    if (!Allows(0.0, JoinM, StraightM: Straight(Prepared[Count - 1], JoinTo), CountDecline: false))
                    {
                        Fits = false;
                    }
                }

                if (!Fits)
                {
                    // A longer prefix includes this hop, so it cannot fit either.
                    break;
                }

                Best = Count;
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Kept =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Declined =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Declined.AddRange(Plan.OmittedCells);
            Declined.AddRange(Plan.ShortRunOmittedCells);
            for (Int32 Index = 0; Index < Plan.Runs.Count; Index += 1)
            {
                if (Index < Best)
                {
                    Kept.AddRange(Plan.Runs[Index].Cells);
                }
                else
                {
                    Declined.AddRange(Plan.Runs[Index].Cells);
                    SmallLoadRules.AddDeclinedPiece();
                }
            }

            ReturnUnclaimed(All, Kept, Declined);
            RunSequencer.SequencedRun? First = Best > 0 ? Prepared[0] : null;
            RunSequencer.SequencedRun? Last = Best > 0 ? Prepared[Best - 1] : null;
            return new RunSplit(Kept, Declined, First, Last);
        }

        /// <summary>
        /// True when every run of a candidate piece can be reached from the piece already
        /// on the haul without passing the cap. The price is the lifecycle hop between the
        /// runs <see cref="CoveragePlanner.PlanRibbon"/> makes. One refused run refuses the piece.
        /// A cap of zero accepts the piece.
        /// </summary>
        /// <param name="Grid">Field the runs are planned on.</param>
        /// <param name="PreviousCells">Cells already on the haul, in drive order.</param>
        /// <param name="CandidateCells">The piece being considered, in drive order.</param>
        /// <returns>True when the candidate may be added.</returns>
        internal static Boolean CandidateRunsFit
            (
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> PreviousCells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> CandidateCells
            )
        {
            if (!SmallLoadRules.HopLimitIsOn)
            {
                return true;
            }

            if ((CandidateCells == null) || (CandidateCells.Count == 0))
            {
                return false;
            }

            CoveragePlanner.PlanResult Next = PlanPiece(CopyCells(CandidateCells), Grid, Ribbon: true, null);
            if (Next.Runs.Count == 0)
            {
                return true;
            }

            RunSequencer.SequencedRun? Previous = null;
            if ((PreviousCells != null) && (PreviousCells.Count > 0))
            {
                CoveragePlanner.PlanResult Prior = PlanPiece(CopyCells(PreviousCells), Grid, Ribbon: true, null);
                if (Prior.Runs.Count > 0)
                {
                    Previous = Prepare(Prior.Runs[Prior.Runs.Count - 1], Grid);
                }
            }

            foreach (CoveragePlanner.Run Run in Next.Runs)
            {
                RunSequencer.SequencedRun Prepared = Prepare(Run, Grid);
                if (Previous != null)
                {
                    Double HopM = LifecyclePlanner.MeasureCutHop(
                        Previous,
                        Prepared,
                        null,
                        SmallLoadRules.TurningRadiusM,
                        Spacing(Grid),
                        Grid).Metres;
                    if (!Allows(0.0, HopM, StraightM: Straight(Previous, Prepared)))
                    {
                        return false;
                    }
                }

                Previous = Prepared;
            }

            return true;
        }

        /// <summary>
        /// Plans one piece with the builder whole_plan uses for that haul.
        /// </summary>
        /// <param name="Cells">Cells in drive order. The planner may own this list.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Ribbon">True for <see cref="CoveragePlanner.PlanRibbon"/>.</param>
        /// <param name="OrientEndXy">Fill anchor for a non-ribbon plan.</param>
        /// <returns>The runs whole_plan would make from this piece alone.</returns>
        private static CoveragePlanner.PlanResult PlanPiece
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Grid Grid,
            Boolean Ribbon,
            (Double X, Double Y)? OrientEndXy
            )
        {
            Double BladeM = SmallLoadRules.BladeWidthM;
            if (Ribbon)
            {
                Double CircleFt = SmallLoadRules.TurningRadiusM
                    / (Constants.HALF_SCALE * Constants.FEET_TO_METERS);
                return CoveragePlanner.PlanRibbon(Cells, Grid, BladeM, CircleFt);
            }

            // Same minimum the guidance planner passes, so a short run is omitted here too.
            return CoveragePlanner.Plan(
                Cells,
                Grid,
                BladeM,
                null,
                OrientEndXy,
                SmallLoadRules.MinimumWorkLengthM);
        }

        /// <summary>Prepares one cut run the way the lifecycle prices a hop.</summary>
        /// <param name="Run">Run from the coverage planner.</param>
        /// <param name="Grid">Field the lineup is clipped to.</param>
        /// <returns>The prepared run.</returns>
        private static RunSequencer.SequencedRun Prepare
            (
            CoveragePlanner.Run Run,
            Grid Grid
            )
        {
            return GuidancePlanner.PrepareCutRun(
                Run,
                Spacing(Grid),
                Grid,
                SmallLoadRules.EquipmentLengthM);
        }

        /// <summary>Sample step the lifecycle uses between poses.</summary>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The step, in metres.</returns>
        private static Double Spacing
            (
            Grid Grid
            )
        {
            return Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
        }

        /// <summary>
        /// Puts any input cell the runs did not claim onto the declined list,
        /// so a cell cannot vanish between the haul and the grid.
        /// </summary>
        /// <param name="All">Every cell of the piece.</param>
        /// <param name="Kept">Cells already accepted.</param>
        /// <param name="Declined">Cells already refused. Missing cells are added here.</param>
        private static void ReturnUnclaimed
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> All,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Kept,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Declined
            )
        {
            HashSet<(Int32 Bx, Int32 By, Int64 DepthBits)> Claimed =
                new HashSet<(Int32 Bx, Int32 By, Int64 DepthBits)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Kept)
            {
                Claimed.Add((Entry.Cell.Bx, Entry.Cell.By, BitConverter.DoubleToInt64Bits(Entry.DepthM)));
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Declined)
            {
                Claimed.Add((Entry.Cell.Bx, Entry.Cell.By, BitConverter.DoubleToInt64Bits(Entry.DepthM)));
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in All)
            {
                (Int32 Bx, Int32 By, Int64 DepthBits) Key =
                    (Entry.Cell.Bx, Entry.Cell.By, BitConverter.DoubleToInt64Bits(Entry.DepthM));
                if (Claimed.Add(Key))
                {
                    Declined.Add(Entry);
                }
            }
        }

        /// <summary>Copies cells so the ribbon planner can own the list.</summary>
        /// <param name="Cells">Cells in drive order.</param>
        /// <returns>A new list with the same entries.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CopyCells
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            return new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Cells);
        }

        /// <summary>
        /// Driven blade-up between two work ends, including the lineup the active mode will draw.
        /// The poses are turned into the same prepared runs the lifecycle builds, then measured
        /// with <see cref="LifecyclePlanner.MeasureCutHop"/>.
        /// </summary>
        /// <param name="Grid">Field the connector is planned on.</param>
        /// <param name="FromX">Easting where the previous cut ends.</param>
        /// <param name="FromY">Northing where the previous cut ends.</param>
        /// <param name="FromEast">East component of the heading the previous cut was driving.</param>
        /// <param name="FromNorth">North component of that heading.</param>
        /// <param name="ToX">Easting where the next cut starts.</param>
        /// <param name="ToY">Northing where the next cut starts.</param>
        /// <param name="ToEast">East component of the heading the next cut will drive.</param>
        /// <param name="ToNorth">North component of that heading.</param>
        /// <returns>Metres along the exit, the connector, and the entry.</returns>
        internal static Double DrivenMetres
            (
            Grid Grid,
            Double FromX,
            Double FromY,
            Double FromEast,
            Double FromNorth,
            Double ToX,
            Double ToY,
            Double ToEast,
            Double ToNorth
            )
        {
            if (Grid == null)
            {
                return 0.0;
            }

            (Double East, Double North) FromHeading = Unit(FromEast, FromNorth, ToX - FromX, ToY - FromY);
            (Double East, Double North) ToHeading = Unit(ToEast, ToNorth, ToX - FromX, ToY - FromY);
            Double SpacingM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
            Double LineupM = SmallLoadRules.EquipmentLengthM;
            // A short step gives the run a heading. The work end stays on the pose that was priced.
            CoveragePlanner.Run FromRun = StraightRun(
                FromX - FromHeading.East,
                FromY - FromHeading.North,
                FromX,
                FromY,
                Compass(FromHeading.East, FromHeading.North));
            CoveragePlanner.Run ToRun = StraightRun(
                ToX,
                ToY,
                ToX + ToHeading.East,
                ToY + ToHeading.North,
                Compass(ToHeading.East, ToHeading.North));
            return LifecyclePlanner.MeasureCutHop(
                GuidancePlanner.PrepareCutRun(FromRun, SpacingM, Grid, LineupM),
                GuidancePlanner.PrepareCutRun(ToRun, SpacingM, Grid, LineupM),
                null,
                SmallLoadRules.TurningRadiusM,
                SpacingM,
                Grid).Metres;
        }

        /// <summary>One straight step used only to price a hop. It carries no cells.</summary>
        /// <param name="StartX">Step start easting.</param>
        /// <param name="StartY">Step start northing.</param>
        /// <param name="EndX">Step end easting.</param>
        /// <param name="EndY">Step end northing.</param>
        /// <param name="HeadingDeg">Compass heading, 0 north.</param>
        /// <returns>A run whose centerline is that step.</returns>
        private static CoveragePlanner.Run StraightRun
            (
            Double StartX,
            Double StartY,
            Double EndX,
            Double EndY,
            Double HeadingDeg
            )
        {
            return new CoveragePlanner.Run(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                (StartX, StartY),
                (EndX, EndY),
                HeadingDeg,
                0.0);
        }

        /// <summary>Compass heading, 0 north, clockwise.</summary>
        /// <param name="East">East component.</param>
        /// <param name="North">North component.</param>
        /// <returns>Degrees in 0..360.</returns>
        private static Double Compass
            (
            Double East,
            Double North
            )
        {
            if (((East * East) + (North * North)) < HEADING_EPSILON)
            {
                return 0.0;
            }

            Double Degrees = Math.Atan2(East, North) * Constants.DEGREES_PER_HALF_TURN / Math.PI;
            if (Degrees < 0.0)
            {
                Degrees += Constants.DEGREES_PER_TURN;
            }

            return Degrees;
        }

        /// <summary>
        /// Unit vector. A zero vector is replaced by the fallback, then by east.
        /// </summary>
        /// <param name="East">East component.</param>
        /// <param name="North">North component.</param>
        /// <param name="FallbackEast">East component used when the first vector is zero.</param>
        /// <param name="FallbackNorth">North component used when the first vector is zero.</param>
        /// <returns>A unit vector.</returns>
        private static (Double East, Double North) Unit
            (
            Double East,
            Double North,
            Double FallbackEast,
            Double FallbackNorth
            )
        {
            Double Length = Math.Sqrt((East * East) + (North * North));
            if (Length < HEADING_EPSILON)
            {
                East = FallbackEast;
                North = FallbackNorth;
                Length = Math.Sqrt((East * East) + (North * North));
            }

            if (Length < HEADING_EPSILON)
            {
                return (1.0, 0.0);
            }

            return (East / Length, North / Length);
        }

        /// <summary>
        /// Records which planner step wrote a haul's cut cells, and the later runs
        /// the coverage plan of those cells would have made. Measurement only.
        /// The cells, the haul, and the cap decision are not changed.
        /// A cap of zero records the step and does not plan.
        /// </summary>
        /// <param name="Pass">Haul whose cut list was just written.</param>
        /// <param name="Grid">Field the runs are planned on.</param>
        /// <param name="Step">
        /// The step that wrote the cells: flow ribbon, thin-cut, cluster, leftover packer,
        /// cleanup sweep, speck merge, loose-cell splice, residue sweep, or other.
        /// </param>
        internal static void NoteCutAssembly
            (
            Pass Pass,
            Grid Grid,
            String Step
            )
        {
            Pass.CutAssemblyStep = String.IsNullOrEmpty(Step) ? "other" : Step;
            Pass.DecisionRunEnds = new List<(Int32 Bx, Int32 By)>();
            Pass.DecisionRunsRecorded = false;
            if (!SmallLoadRules.HopLimitIsOn
                || (Grid == null)
                || (Pass.CutCells == null)
                || (Pass.CutCells.Count == 0))
            {
                return;
            }

            // A copy, so the measurement plan cannot rearrange the haul's own list.
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells = CopyCells(Pass.CutCells);
            (Double X, Double Y)? Orient = null;
            if (!Pass.RibbonOrder && (Pass.FillCells != null) && (Pass.FillCells.Count > 0))
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) FirstFill = Pass.FillCells[0];
                Orient = Grid.CellCenterXy(FirstFill.Cell.Bx, FirstFill.Cell.By);
            }

            CoveragePlanner.PlanResult Plan = PlanPiece(Cells, Grid, Pass.RibbonOrder, Orient);
            Pass.DecisionRunsRecorded = true;
            for (Int32 Index = 1; Index < Plan.Runs.Count; Index += 1)
            {
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> RunCells = Plan.Runs[Index].Cells;
                if ((RunCells == null) || (RunCells.Count == 0))
                {
                    continue;
                }

                // Either end, so a run the sequencer flips still matches the plan.
                Pass.DecisionRunEnds.Add(RunCells[0].Cell);
                Pass.DecisionRunEnds.Add(RunCells[RunCells.Count - 1].Cell);
            }
        }

        /// <summary>
        /// Keeps the recorded step when a rebuild did not change the cut,
        /// and records a new step when it did. The cut list itself is not edited.
        /// </summary>
        /// <param name="From">Haul before the rebuild.</param>
        /// <param name="To">Haul the rebuild produced. Its cut is already copied or replaced.</param>
        /// <param name="Grid">Field the runs are planned on.</param>
        /// <param name="StepIfChanged">Step name used when the cut cells are not the same sequence.</param>
        internal static void RetagIfCutChanged
            (
            Pass From,
            Pass To,
            Grid Grid,
            String StepIfChanged
            )
        {
            if (SameCut(From, To))
            {
                return;
            }

            NoteCutAssembly(To, Grid, StepIfChanged);
        }

        /// <summary>
        /// True when two hauls list the same cut cells in the same order.
        /// </summary>
        /// <param name="From">Haul before the rebuild.</param>
        /// <param name="To">Haul after the rebuild.</param>
        /// <returns>True when every cell and depth matches.</returns>
        private static Boolean SameCut
            (
            Pass From,
            Pass To
            )
        {
            if ((From.CutCells == null) || (To.CutCells == null)
                || (From.CutCells.Count != To.CutCells.Count))
            {
                return false;
            }

            for (Int32 Index = 0; Index < From.CutCells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Left = From.CutCells[Index];
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Right = To.CutCells[Index];
                if ((Left.Cell.Bx != Right.Cell.Bx)
                    || (Left.Cell.By != Right.Cell.By)
                    || (BitConverter.DoubleToInt64Bits(Left.DepthM)
                        != BitConverter.DoubleToInt64Bits(Right.DepthM)))
                {
                    return false;
                }
            }

            return true;
        }
    }
}

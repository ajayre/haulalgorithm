using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace HaulBuilder
{
    /// <summary>
    /// Builds the isolated cut, fill, optional grade, and next-cut guidance lifecycle.
    /// </summary>
    static public class LifecyclePlanner
    {
        private const Double CORRIDOR_HEADING_TOLERANCE_DEG = 20.0;
        private const Double CORRIDOR_BRIDGE_HEADING_TOLERANCE_DEG = 30.0;
        private const Double CORRIDOR_LATERAL_TOLERANCE_CELLS = Constants.HALF_SCALE;
        private const Double WORK_LANE_SHIFT_LATERAL_TOLERANCE_CELLS = 2.0;
        private const Double CORRIDOR_GAP_TOLERANCE_CELLS = 2.0;
        private const Double NESTED_FILL_FRAGMENT_MAX_LENGTH_CELLS = 1.25;
        private const Double NESTED_FILL_FRAGMENT_MAX_OFFSET_CELLS = 1.0;
        private const Double FILL_ENVELOPE_MAX_ALONG_GAP_CELLS = 12.0;
        private const Double FILL_ENVELOPE_MAX_WORK_INFLATION = 2.0;
        private const Int32 FILL_ENVELOPE_MINIMUM_FRAGMENT_COUNT = 4;
        private const Double FILL_ENVELOPE_HEADING_BIN_DEG = 5.0;
        private const Int32 FILL_ENVELOPE_PROXIMITY_HEADING_LIMIT = 8;
        private const Int32 FILL_ENVELOPE_SEQUENCE_CANDIDATE_LIMIT = 8;
        private const Double MANUAL_CONNECTOR_PENALTY_M = 100000.0;
        private const Double LOADED_FILL_OVERLAP_PENALTY_M = 100000.0;
        private const Double LOADED_FILL_ALIGNMENT_TOLERANCE_DEG = 20.0;
        private const Int32 CUT_CORRIDOR_EXACT_RUN_LIMIT = 7;

        /// <summary>
        /// Strongly typed production guidance phases.
        /// </summary>
        public enum Phase
        {
            /// <summary>Initial reached pose.</summary>
            Start,
            /// <summary>Blade-up transit within a pass.</summary>
            Transit,
            /// <summary>Explicit blade-up operator takeover.</summary>
            ManualAssist,
            /// <summary>Straight blade-up cut lineup.</summary>
            LineupCut,
            /// <summary>Blade-down cut work.</summary>
            Cut,
            /// <summary>Straight blade-up cut exit.</summary>
            ExitCut,
            /// <summary>Straight blade-up fill lineup.</summary>
            LineupFill,
            /// <summary>Blade-down fill work.</summary>
            Fill,
            /// <summary>Straight blade-up fill exit.</summary>
            ExitFill,
            /// <summary>Blade-up turnaround toward grade work.</summary>
            TurnToGrade,
            /// <summary>Straight blade-up grade lineup.</summary>
            LineupGrade,
            /// <summary>Blade-down grade work over completed fill.</summary>
            Grade,
            /// <summary>Straight blade-up grade exit.</summary>
            ExitGrade,
            /// <summary>Blade-up post-fill or post-grade route to the next cut.</summary>
            TransitToNextCut,
            /// <summary>Final reached pose.</summary>
            End,
        }

        /// <summary>
        /// One pass's pre-sequenced cut and fill work.
        /// </summary>
        public sealed class PassPlan
        {
            /// <summary>Initializes one pass plan.</summary>
            /// <param name="Cut">Sequenced cut work (may be empty when deferred).</param>
            /// <param name="Fill">Sequenced fill work (may be empty when deferred).</param>
            /// <param name="CutOmittedCells">Cut cells omitted for edge/heading policy.</param>
            /// <param name="FillOmittedCells">Fill cells omitted for edge/heading policy.</param>
            /// <param name="CutShortOmittedCells">Cut cells deferred from automatic guidance.</param>
            /// <param name="FillShortOmittedCells">Fill cells deferred from automatic guidance.</param>
            /// <param name="DeferredEntirePass">
            /// True when sequencing failed and the whole remaining allocation was deferred.
            /// </param>
            /// <param name="CutUnrecordedCells">
            /// Cut depth allocated to the pass that guidance neither drives nor defers.
            /// </param>
            /// <param name="FillUnrecordedCells">
            /// Fill depth allocated to the pass that guidance neither drives nor defers.
            /// </param>
            public PassPlan
                (
                RunSequencer.Result Cut,
                RunSequencer.Result Fill,
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>?
                    CutOmittedCells = null,
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>?
                    FillOmittedCells = null,
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>?
                    CutShortOmittedCells = null,
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>?
                    FillShortOmittedCells = null,
                Boolean DeferredEntirePass = false,
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>?
                    CutUnrecordedCells = null,
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>?
                    FillUnrecordedCells = null
                )
            {
                this.Cut = Cut;
                this.Fill = Fill;
                this.CutOmittedCells = CutOmittedCells
                    ?? Array.Empty<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                this.FillOmittedCells = FillOmittedCells
                    ?? Array.Empty<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                this.CutShortOmittedCells = CutShortOmittedCells
                    ?? Array.Empty<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                this.FillShortOmittedCells = FillShortOmittedCells
                    ?? Array.Empty<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                this.DeferredEntirePass = DeferredEntirePass;
                this.CutUnrecordedCells = CutUnrecordedCells
                    ?? Array.Empty<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                this.FillUnrecordedCells = FillUnrecordedCells
                    ?? Array.Empty<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            }

            /// <summary>
            /// Gets cut depth allocated to this pass that guidance neither drives
            /// nor lists as deferred.
            /// </summary>
            public IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                CutUnrecordedCells { get; }

            /// <summary>
            /// Gets fill depth allocated to this pass that guidance neither drives
            /// nor lists as deferred.
            /// </summary>
            public IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                FillUnrecordedCells { get; }

            /// <summary>Gets sequenced cut work.</summary>
            public RunSequencer.Result Cut { get; }

            /// <summary>Gets sequenced fill work.</summary>
            public RunSequencer.Result Fill { get; }

            /// <summary>Gets cut allocations explicitly omitted from guidance.</summary>
            public IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                CutOmittedCells { get; }

            /// <summary>Gets fill allocations explicitly omitted from guidance.</summary>
            public IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                FillOmittedCells { get; }

            /// <summary>
            /// Gets cut cells omitted because their run was below the minimum work length.
            /// </summary>
            public IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                CutShortOmittedCells { get; }

            /// <summary>
            /// Gets fill cells omitted because their run was below the minimum work length.
            /// </summary>
            public IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                FillShortOmittedCells { get; }

            /// <summary>
            /// Gets whether this pass was skipped and fully deferred after sequencing failed.
            /// </summary>
            public Boolean DeferredEntirePass { get; }

            /// <summary>
            /// Gets why sequencing could not build this route. Empty when the route was built.
            /// </summary>
            public String FailureReason { get; internal set; } = String.Empty;

            /// <summary>Gets the number of omitted cut allocations.</summary>
            public Int32 CutOmittedCellCount => CutOmittedCells.Count;

            /// <summary>Gets the number of omitted fill allocations.</summary>
            public Int32 FillOmittedCellCount => FillOmittedCells.Count;
        }

        /// <summary>
        /// One explicit lifecycle segment.
        /// </summary>
        public sealed class Segment
        {
            /// <summary>Initializes one lifecycle segment.</summary>
            public Segment
                (
                Phase Phase,
                Boolean BladeDown,
                List<(Double X, Double Y)> Points
                ) : this(Phase, BladeDown, Points, false)
            {
            }

            /// <summary>Initializes one lifecycle segment with explicit payload state.</summary>
            public Segment
                (
                Phase Phase,
                Boolean BladeDown,
                List<(Double X, Double Y)> Points,
                Boolean Loaded
                )
            {
                this.Phase = Phase;
                this.BladeDown = BladeDown;
                this.Points = Points;
                this.Loaded = Loaded;
            }

            /// <summary>Gets the strongly typed phase.</summary>
            public Phase Phase { get; }

            /// <summary>Gets whether this is blade-down work.</summary>
            public Boolean BladeDown { get; }

            /// <summary>Gets ordered centerline points.</summary>
            public List<(Double X, Double Y)> Points { get; }

            /// <summary>Gets the one-based haul route that owns this segment.</summary>
            public Int32 RouteNumber { get; internal set; }

            /// <summary>Gets whether the tractor-scraper is carrying material.</summary>
            public Boolean Loaded { get; internal set; }
        }

        /// <summary>
        /// Complete production lifecycle result.
        /// </summary>
        public sealed class Result
        {
            /// <summary>Initializes one lifecycle result.</summary>
            public Result
                (
                Boolean Success,
                List<Segment> Segments,
                Int32 ManualAssistCount,
                Double DistanceM,
                String FailureReason
                )
            {
                this.Success = Success;
                this.Segments = Segments;
                this.ManualAssistCount = ManualAssistCount;
                this.DistanceM = DistanceM;
                this.FailureReason = FailureReason;
            }

            /// <summary>Gets whether every required nominal transit exists.</summary>
            public Boolean Success { get; }

            /// <summary>Gets all explicit lifecycle segments.</summary>
            public List<Segment> Segments { get; }

            /// <summary>Gets the number of explicit operator assists.</summary>
            public Int32 ManualAssistCount { get; }

            /// <summary>Gets total nominal centerline distance.</summary>
            public Double DistanceM { get; }

            /// <summary>Gets an explicit failure reason.</summary>
            public String FailureReason { get; }
        }

        /// <summary>
        /// Builds every pass and the mandatory post-fill transition.
        /// </summary>
        static public Result Build
            (
            List<PassPlan> Passes,
            Boolean GradeReturn,
            Double PreferredLineupM,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            Action<Int32, Int32>? Progress = null,
            Boolean FillSequencesPrepared = false,
            CancellationToken CancellationToken = default
            )
        {
            if (Passes == null) throw new ArgumentNullException(nameof(Passes));
            List<Segment> Segments = new List<Segment>();
            Int32 ManualAssistCount = 0;
            ConnectorPlanner.Pose? Current = null;
            Progress?.Invoke(0, Passes.Count);

            for (Int32 PassIndex = 0; PassIndex < Passes.Count; PassIndex += 1)
            {
                CancellationToken.ThrowIfCancellationRequested();
                Int32 RouteSegmentStartIndex = Segments.Count;
                PassPlan Pass = Passes[PassIndex];
                if (!Pass.Cut.Success || !Pass.Fill.Success)
                {
                    return Failure(Segments, ManualAssistCount,
                        String.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Pass {0} cut or fill sequencing failed before lifecycle construction.",
                            PassIndex + 1));
                }

                RunSequencer.Result LifecycleCut = Pass.Cut;
                Boolean RibbonDrive = Pass.Cut.Runs.Any(Run => Run.Run.DrivePoints != null)
                    || Pass.Fill.Runs.Any(Run => Run.Run.DrivePoints != null);
                if (Pass.Cut.Runs.Count > 0)
                {
                    // A ribbon is already one drive. Reordering it hunts for a
                    // lane connector and drops the blade-down curve.
                    if (!RibbonDrive)
                    {
                        LifecycleCut = BuildContinuousCutSequence(
                            Pass.Cut,
                            Current,
                            Pass.Fill.Runs.Count == 0
                                ? null
                                : Pass.Fill.Runs[0].EntryPose,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field);
                    }
                    ConnectorPlanner.Pose CutEntry =
                        HeadingIntoRun(LifecycleCut.Runs[0]);
                    if (Current.HasValue)
                    {
                        if (!AppendTransit(
                            Segments, ref ManualAssistCount, Current.Value, CutEntry,
                            Phase.TransitToNextCut, MinimumRadiusM, SampleSpacingM, Field,
                            out String FailureReason))
                        {
                            if (!RibbonDrive)
                            {
                                return Failure(Segments, ManualAssistCount,
                                    String.Format(System.Globalization.CultureInfo.InvariantCulture,
                                        "Pass {0} fill or grade exit cannot reach the next cut lineup: {1}",
                                        PassIndex + 1,
                                        FailureReason));
                            }
                            // A straight chord arrives on its own heading, not the lineup's.
                            // Leave the field for this one join so the turn can meet the lineup.
                            AppendRibbonJoin(
                                Segments, ref ManualAssistCount, Current.Value, CutEntry,
                                Phase.TransitToNextCut, MinimumRadiusM, SampleSpacingM, Field);
                        }
                    }
                    if (!Current.HasValue)
                    {
                        Segments.Add(new Segment(Phase.Start, false,
                            new List<(Double X, Double Y)> { (CutEntry.X, CutEntry.Y) }));
                    }
                    AppendWorkSequence(Segments, LifecycleCut, Phase.LineupCut,
                        Phase.Cut, Phase.ExitCut, Phase.Transit,
                        MinimumRadiusM, SampleSpacingM, Field, ref ManualAssistCount);
                    Current = LifecycleCut.Runs[
                        LifecycleCut.Runs.Count - 1].ExitPose;
                }

                RunSequencer.Result LifecycleFill = Pass.Fill;
                if (Pass.Fill.Runs.Count > 0)
                {
                    LifecycleFill = GradeReturn && !FillSequencesPrepared
                        ? BuildContinuousFillSequence(
                            Pass.Fill,
                            Current,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field)
                        : Pass.Fill;
                    ConnectorPlanner.Pose FillEntry =
                        HeadingIntoRun(LifecycleFill.Runs[0]);
                    if (Current.HasValue)
                    {
                        if (!AppendTransit(
                            Segments, ref ManualAssistCount, Current.Value, FillEntry,
                            Phase.Transit, MinimumRadiusM, SampleSpacingM, Field,
                            out String FailureReason))
                        {
                            if (!RibbonDrive)
                            {
                                return Failure(Segments, ManualAssistCount,
                                    String.Format(System.Globalization.CultureInfo.InvariantCulture,
                                        "Pass {0} cut exit cannot reach the fill lineup: {1}",
                                        PassIndex + 1,
                                        FailureReason));
                            }
                            AppendRibbonJoin(
                                Segments, ref ManualAssistCount, Current.Value, FillEntry,
                                Phase.Transit, MinimumRadiusM, SampleSpacingM, Field);
                        }
                    }
                    AppendWorkSequence(Segments, LifecycleFill, Phase.LineupFill,
                        Phase.Fill, Phase.ExitFill, Phase.Transit,
                        MinimumRadiusM, SampleSpacingM, Field, ref ManualAssistCount);
                    Current = LifecycleFill.Runs[
                        LifecycleFill.Runs.Count - 1].ExitPose;
                }

                if (GradeReturn && (Pass.Fill.Runs.Count > 0))
                {
                    List<RunSequencer.SequencedRun> GradeRuns = BuildGradeRuns(
                        LifecycleFill.Runs,
                        PreferredLineupM,
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field);
                    ConnectorPlanner.Pose GradeEntry = HeadingIntoRun(GradeRuns[0]);
                    if (Current.HasValue)
                    {
                        if (!AppendTransit(
                            Segments, ref ManualAssistCount, Current.Value, GradeEntry,
                            Phase.TurnToGrade, MinimumRadiusM, SampleSpacingM, Field,
                            out String FailureReason))
                        {
                            if (!RibbonDrive)
                            {
                                return Failure(Segments, ManualAssistCount,
                                    String.Format(System.Globalization.CultureInfo.InvariantCulture,
                                        "Pass {0} fill exit cannot reach the grade lineup: {1}",
                                        PassIndex + 1,
                                        FailureReason));
                            }
                            AppendRibbonJoin(
                                Segments, ref ManualAssistCount, Current.Value, GradeEntry,
                                Phase.TurnToGrade, MinimumRadiusM, SampleSpacingM, Field);
                        }
                    }
                    Boolean GradeRunsAppended = CanRetraceFillConnectors(LifecycleFill)
                        ? AppendPreparedRunsWithReversedConnectors(
                            Segments,
                            GradeRuns,
                            LifecycleFill.Connectors,
                            Phase.LineupGrade,
                            Phase.Grade,
                            Phase.ExitGrade,
                            ref ManualAssistCount)
                        : AppendPreparedRuns(
                            Segments,
                            GradeRuns,
                            Phase.LineupGrade,
                            Phase.Grade,
                            Phase.ExitGrade,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            ref ManualAssistCount,
                            out String GradeFailureReason);
                    if (!GradeRunsAppended)
                    {
                        if (!RibbonDrive)
                        {
                            return Failure(Segments, ManualAssistCount,
                                String.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "Pass {0} disconnected grade runs cannot be connected in-field.",
                                    PassIndex + 1));
                        }
                        // Grade is a retrace. A ribbon still keeps its cut and fill.
                    }
                    Current = GradeRuns[GradeRuns.Count - 1].ExitPose;
                }

                // Assign ownership only after every segment for this pass is known;
                // this includes inbound next-cut transit constructed at pass start.
                Boolean Loaded = false;
                for (Int32 SegmentIndex = RouteSegmentStartIndex;
                    SegmentIndex < Segments.Count;
                    SegmentIndex += 1)
                {
                    Segment Segment = Segments[SegmentIndex];
                    Segment.RouteNumber = PassIndex + 1;
                    // Every haul route arrives at its first cut empty. Cutting
                    // changes the payload to loaded; it stays loaded through all
                    // fill runs, then grading or the next-cut transit is empty.
                    if ((Segment.Phase == Phase.TransitToNextCut)
                        || (Segment.Phase == Phase.TurnToGrade)
                        || (Segment.Phase == Phase.LineupGrade)
                        || (Segment.Phase == Phase.Grade)
                        || (Segment.Phase == Phase.ExitGrade))
                    {
                        Loaded = false;
                    }
                    else if ((Segment.Phase == Phase.LineupFill)
                        || (Segment.Phase == Phase.Fill)
                        || (Segment.Phase == Phase.ExitFill))
                    {
                        Loaded = true;
                    }
                    Segment.Loaded = Loaded;
                    if (Segment.Phase == Phase.Cut)
                    {
                        Loaded = true;
                    }
                }

                Progress?.Invoke(PassIndex + 1, Passes.Count);
            }

            if (Current.HasValue)
            {
                Segment End = new Segment(Phase.End, false,
                    new List<(Double X, Double Y)> { (Current.Value.X, Current.Value.Y) });
                End.RouteNumber = Passes.Count;
                Segments.Add(End);
            }
            // The coverage opener samples a different grid from the check, so a
            // corner can still fail after it. This pass uses the check's samples.
            OpenBladeDownBends(Segments, MinimumRadiusM);
            // A grade can end facing the opposite way from the next cut. A missing turn is a heading jump.
            CloseHeadingGaps(Segments, MinimumRadiusM, SampleSpacingM, Field);
            return new Result(true, Segments, ManualAssistCount,
                TotalDistance(Segments), String.Empty);
        }

        /// <summary>
        /// Opens a polyline the drivability sample rejects, including a transit.
        /// Endpoints stay. A path that is already legal is left as drawn.
        /// </summary>
        /// <param name="Segments">Lifecycle segments, in drive order.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        private static void OpenBladeDownBends
            (
            List<Segment> Segments,
            Double RadiusM
            )
        {
            if ((Segments == null) || !(RadiusM > 0.0))
            {
                return;
            }

            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                Segment Segment = Segments[Index];
                if ((Segment.Points == null) || (Segment.Points.Count < 3))
                {
                    continue;
                }

                // Copy first. The point list can be shared with another segment.
                List<(Double X, Double Y)> Opened = DrivabilityCheck.OpenUntilDrivable(
                    new List<(Double X, Double Y)>(Segment.Points),
                    RadiusM);
                if (SamePolyline(Segment.Points, Opened))
                {
                    continue;
                }

                Segments[Index] = new Segment(
                    Segment.Phase,
                    Segment.BladeDown,
                    Opened,
                    Segment.Loaded)
                {
                    RouteNumber = Segment.RouteNumber,
                };
            }
        }

        /// <summary>
        /// Reports whether two polylines are the same path.
        /// </summary>
        /// <param name="Left">Points already on the segment.</param>
        /// <param name="Right">Points the opener returned.</param>
        /// <returns>True when every point matches.</returns>
        private static Boolean SamePolyline
            (
            List<(Double X, Double Y)> Left,
            List<(Double X, Double Y)> Right
            )
        {
            if ((Left == null) || (Right == null) || (Left.Count != Right.Count))
            {
                return false;
            }

            for (Int32 Index = 0; Index < Left.Count; Index += 1)
            {
                if ((Math.Abs(Left[Index].X - Right[Index].X) > 1e-9)
                    || (Math.Abs(Left[Index].Y - Right[Index].Y) > 1e-9))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Inserts a turning connector where two driven segments meet at more than the heading-jump limit.
        /// The haul stays on the path it already has. Only a join the drivability check would reject is filled in.
        /// </summary>
        /// <param name="Segments">Lifecycle segments, in drive order.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        /// <param name="SampleSpacingM">Connector sample spacing, in metres.</param>
        /// <param name="Field">Field the connector may leave when that is allowed.</param>
        internal static void CloseHeadingGaps
            (
            List<Segment> Segments,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            List<Int32> Sampled = new List<Int32>();
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                Segment Segment = Segments[Index];
                if ((Segment.RouteNumber <= 0) || (Segment.Points == null) || (Segment.Points.Count < 2))
                {
                    continue;
                }

                if (PolylineLength(Segment.Points) < 0.05)
                {
                    continue;
                }

                Sampled.Add(Index);
            }

            // Walk backwards so an insert does not skip the next pair.
            for (Int32 Pair = Sampled.Count - 1; Pair >= 1; Pair -= 1)
            {
                Segment Before = Segments[Sampled[Pair - 1]];
                Segment After = Segments[Sampled[Pair]];
                // Same chord the drivability check rejects. A smaller kink is already legal.
                if (!DrivabilityCheck.JoinsWithHeadingJump(Before.Points, After.Points))
                {
                    continue;
                }

                Double Leave = CompassOf(Before.Points, false);
                Double Arrive = CompassOf(After.Points, true);
                (Double X, Double Y) From = Before.Points[Before.Points.Count - 1];
                (Double X, Double Y) To = After.Points[0];
                TransitPlanner.Result Transit = TransitPlanner.Connect(
                    new ConnectorPlanner.Pose(From.X, From.Y, Leave),
                    new ConnectorPlanner.Pose(To.X, To.Y, Arrive),
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    EdgeAllowanceM: Field.GridSizeM,
                    AllowForwardDetour: true);
                if (!Transit.Success || (Transit.Points == null) || (Transit.Points.Count < 2)
                    || DrivabilityCheck.JoinsWithHeadingJump(Before.Points, Transit.Points)
                    || DrivabilityCheck.JoinsWithHeadingJump(Transit.Points, After.Points))
                {
                    // The in-field turn cannot arrive on the lineup. One join may leave.
                    using (GuidanceOptions.PushAllowLeaveField(true))
                    {
                        Transit = TransitPlanner.Connect(
                            new ConnectorPlanner.Pose(From.X, From.Y, Leave),
                            new ConnectorPlanner.Pose(To.X, To.Y, Arrive),
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            EdgeAllowanceM: Field.GridSizeM,
                            AllowForwardDetour: true);
                    }
                }

                if (!Transit.Success || (Transit.Points == null) || (Transit.Points.Count < 2))
                {
                    continue;
                }

                if (PolylineLength(Transit.Points) < 0.05)
                {
                    continue;
                }

                // A connector that still jumps at either end would not clear the check.
                if (DrivabilityCheck.JoinsWithHeadingJump(Before.Points, Transit.Points)
                    || DrivabilityCheck.JoinsWithHeadingJump(Transit.Points, After.Points))
                {
                    continue;
                }

                Segment Join = new Segment(Phase.TransitToNextCut, false, Transit.Points);
                Join.RouteNumber = After.RouteNumber;
                Segments.Insert(Sampled[Pair], Join);
            }
        }

        /// <summary>
        /// Compass bearing of the first or last chord. North is 0 and east is 90, matching the connector poses.
        /// </summary>
        /// <param name="Points">Polyline with at least two points.</param>
        /// <param name="Arrival">True for the first chord. False for the last chord.</param>
        /// <returns>Compass degrees, 0 to 360.</returns>
        private static Double CompassOf
            (
            List<(Double X, Double Y)> Points,
            Boolean Arrival
            )
        {
            // The same half-metre look the drivability check uses. A one-point stub is not the heading.
            Int32 From;
            Int32 To;
            if (Arrival)
            {
                Double Run = 0.0;
                To = 1;
                while ((To < (Points.Count - 1)) && (Run < 0.5))
                {
                    Double StepX = Points[To].X - Points[To - 1].X;
                    Double StepY = Points[To].Y - Points[To - 1].Y;
                    Run += Math.Sqrt((StepX * StepX) + (StepY * StepY));
                    if (Run >= 0.5)
                    {
                        break;
                    }

                    To += 1;
                }

                From = 0;
            }
            else
            {
                Double Back = 0.0;
                From = Points.Count - 2;
                while ((From > 0) && (Back < 0.5))
                {
                    Double StepX = Points[From + 1].X - Points[From].X;
                    Double StepY = Points[From + 1].Y - Points[From].Y;
                    Back += Math.Sqrt((StepX * StepX) + (StepY * StepY));
                    if (Back >= 0.5)
                    {
                        break;
                    }

                    From -= 1;
                }

                To = Points.Count - 1;
            }

            Double Dx = Points[To].X - Points[From].X;
            Double Dy = Points[To].Y - Points[From].Y;
            Double Compass = (Math.Atan2(Dx, Dy) * 180.0 / Math.PI) + 360.0;
            return Compass % 360.0;
        }

        /// <summary>
        /// Appends cut or fill runs and the connectors between them.
        /// A stored connector that does not leave on the path already drawn,
        /// or does not arrive on the next run, is rebuilt so the join is drivable.
        /// </summary>
        /// <param name="Output">Lifecycle segments.</param>
        /// <param name="Sequence">Runs and their stored connectors.</param>
        /// <param name="LineupPhase">Phase of the straight entry.</param>
        /// <param name="WorkPhase">Phase of the blade-down path.</param>
        /// <param name="ExitPhase">Phase of the straight exit.</param>
        /// <param name="TransitPhase">Phase of the connector.</param>
        /// <param name="MinimumRadiusM">Turning-circle radius in metres.</param>
        /// <param name="SampleSpacingM">Connector sample spacing in metres.</param>
        /// <param name="Field">Field the connector may leave when that is allowed.</param>
        /// <param name="ManualAssistCount">Operator alignments, updated when a rebuilt connector needs one.</param>
        private static void AppendWorkSequence
            (
            List<Segment> Output,
            RunSequencer.Result Sequence,
            Phase LineupPhase,
            Phase WorkPhase,
            Phase ExitPhase,
            Phase TransitPhase,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            ref Int32 ManualAssistCount
            )
        {
            for (Int32 Index = 0; Index < Sequence.Runs.Count; Index += 1)
            {
                if (Index > 0)
                {
                    // The stored jog was aimed at the nominal heading. The blade
                    // actually arrives on the drawn path, which can be off that
                    // heading, and a straight jog then kinks.
                    ConnectorPlanner.Pose Leave = HeadingAlongArrival(
                        Sequence.Runs[Index - 1].ExitPose,
                        Output);
                    ConnectorPlanner.Pose Arrive = HeadingIntoRun(Sequence.Runs[Index]);
                    TransitPlanner.Result Connector = Sequence.Connectors[Index - 1];
                    Boolean Replanned = false;
                    if (!ConnectorMatchesPoses(Connector, Leave, Arrive))
                    {
                        Replanned = AppendTransit(
                            Output,
                            ref ManualAssistCount,
                            Leave,
                            Arrive,
                            TransitPhase,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            out String _);
                    }
                    if (!Replanned)
                    {
                        AppendSequenceConnector(
                            Output,
                            ref ManualAssistCount,
                            Connector,
                            TransitPhase,
                            WorkPhase,
                            Sequence.Runs[Index - 1].EndCoverageShortfallM,
                            Sequence.Runs[Index].StartCoverageShortfallM);
                    }
                }
                AppendPreparedRun(Output, Sequence.Runs[Index], LineupPhase, WorkPhase, ExitPhase);
            }
        }

        /// <summary>
        /// True when a stored connector leaves on <paramref name="Leave"/> and
        /// arrives on <paramref name="Arrive"/>, within the jog tolerance.
        /// </summary>
        /// <param name="Connector">Connector already planned for this gap.</param>
        /// <param name="Leave">Heading the previous path actually departed on.</param>
        /// <param name="Arrive">Heading the next run is drawn on.</param>
        /// <returns>False when the connector would kink at either end.</returns>
        private static Boolean ConnectorMatchesPoses
            (
            TransitPlanner.Result Connector,
            ConnectorPlanner.Pose Leave,
            ConnectorPlanner.Pose Arrive
            )
        {
            if ((Connector.Points == null) || (Connector.Points.Count < 2))
            {
                return false;
            }

            Double LeaveChord = ChordCompass(Connector.Points, true);
            Double ArriveChord = ChordCompass(Connector.Points, false);
            return (HeadingDifferenceDeg(LeaveChord, Leave.HeadingDeg) <= 8.0)
                && (HeadingDifferenceDeg(ArriveChord, Arrive.HeadingDeg) <= 8.0);
        }

        /// <summary>Compass heading of about the first or last half metre of a connector.</summary>
        /// <param name="Points">Connector in drive order.</param>
        /// <param name="FromStart">True reads the arrival end. False reads the departure end.</param>
        /// <returns>Degrees, 0 north, clockwise.</returns>
        private static Double ChordCompass
            (
            List<(Double X, Double Y)> Points,
            Boolean FromStart
            )
        {
            const Double LookM = 0.5;
            if (FromStart)
            {
                Double Run = 0.0;
                Int32 End = 1;
                while ((End < Points.Count - 1) && (Run < LookM))
                {
                    Run += Distance(Points[End - 1], Points[End]);
                    if (Run >= LookM)
                    {
                        break;
                    }

                    End += 1;
                }

                return BearingDeg(Points[0], Points[End]);
            }

            Double Back = 0.0;
            Int32 Start = Points.Count - 2;
            while ((Start > 0) && (Back < LookM))
            {
                Back += Distance(Points[Start], Points[Start + 1]);
                if (Back >= LookM)
                {
                    break;
                }

                Start -= 1;
            }

            return BearingDeg(Points[Start], Points[Points.Count - 1]);
        }

        /// <summary>
        /// Replaces compatible internal cut turns with short blade-up jogs. The first
        /// entry lineup and final exit lineup remain unchanged; only the poses between
        /// nearby, similarly aligned cut fragments are compacted.
        /// </summary>
        static public RunSequencer.Result BuildContinuousCutSequence
            (
            RunSequencer.Result Sequence,
            ConnectorPlanner.Pose? Inbound,
            ConnectorPlanner.Pose? Outbound,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            if (Sequence == null) throw new ArgumentNullException(nameof(Sequence));
            if (!Sequence.Success || (Sequence.Runs.Count <= 1)) return Sequence;
            if (Sequence.Runs.Count > CUT_CORRIDOR_EXACT_RUN_LIMIT)
            {
                return CompactAdjacentCutRuns(Sequence, MinimumRadiusM, SampleSpacingM, Field);
            }

            Int32 RunCount = Sequence.Runs.Count;
            RunSequencer.SequencedRun[,] Options =
                new RunSequencer.SequencedRun[RunCount, 2];
            for (Int32 RunIndex = 0; RunIndex < RunCount; RunIndex += 1)
            {
                Options[RunIndex, 0] = Sequence.Runs[RunIndex];
                Options[RunIndex, 1] = ReverseSequencedRun(Sequence.Runs[RunIndex]);
            }

            TransitPlanner.Result?[,,,] Transitions =
                new TransitPlanner.Result?[RunCount, 2, RunCount, 2];
            for (Int32 FirstIndex = 0; FirstIndex < RunCount; FirstIndex += 1)
            {
                for (Int32 FirstOrientation = 0; FirstOrientation < 2; FirstOrientation += 1)
                {
                    for (Int32 SecondIndex = 0; SecondIndex < RunCount; SecondIndex += 1)
                    {
                        if (FirstIndex == SecondIndex) continue;
                        for (Int32 SecondOrientation = 0; SecondOrientation < 2; SecondOrientation += 1)
                        {
                            Transitions[
                                FirstIndex,
                                FirstOrientation,
                                SecondIndex,
                                SecondOrientation] = BuildCutConnector(
                                    Options[FirstIndex, FirstOrientation],
                                    Options[SecondIndex, SecondOrientation],
                                    MinimumRadiusM,
                                    SampleSpacingM,
                                    Field);
                        }
                    }
                }
            }

            Int32 StateCount = 1 << RunCount;
            Double[,,] Costs = new Double[StateCount, RunCount, 2];
            Int32[,,] PreviousIndices = new Int32[StateCount, RunCount, 2];
            Int32[,,] PreviousOrientations = new Int32[StateCount, RunCount, 2];
            for (Int32 Mask = 0; Mask < StateCount; Mask += 1)
            {
                for (Int32 RunIndex = 0; RunIndex < RunCount; RunIndex += 1)
                {
                    for (Int32 Orientation = 0; Orientation < 2; Orientation += 1)
                    {
                        Costs[Mask, RunIndex, Orientation] = Double.PositiveInfinity;
                        PreviousIndices[Mask, RunIndex, Orientation] = -1;
                        PreviousOrientations[Mask, RunIndex, Orientation] = -1;
                    }
                }
            }

            for (Int32 RunIndex = 0; RunIndex < RunCount; RunIndex += 1)
            {
                for (Int32 Orientation = 0; Orientation < 2; Orientation += 1)
                {
                    Double StartCostM = AnchorConnectorCost(
                        Inbound,
                        Options[RunIndex, Orientation].EntryPose,
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field);
                    Costs[1 << RunIndex, RunIndex, Orientation] = StartCostM;
                }
            }

            for (Int32 Mask = 1; Mask < StateCount; Mask += 1)
            {
                for (Int32 LastIndex = 0; LastIndex < RunCount; LastIndex += 1)
                {
                    for (Int32 LastOrientation = 0; LastOrientation < 2; LastOrientation += 1)
                    {
                        Double CurrentCostM = Costs[Mask, LastIndex, LastOrientation];
                        if (!Double.IsFinite(CurrentCostM)) continue;
                        for (Int32 NextIndex = 0; NextIndex < RunCount; NextIndex += 1)
                        {
                            if ((Mask & (1 << NextIndex)) != 0) continue;
                            for (Int32 NextOrientation = 0; NextOrientation < 2; NextOrientation += 1)
                            {
                                TransitPlanner.Result? Connector = Transitions[
                                    LastIndex,
                                    LastOrientation,
                                    NextIndex,
                                    NextOrientation];
                                if ((Connector == null) || !Connector.Success) continue;
                                Int32 NextMask = Mask | (1 << NextIndex);
                                Double CandidateCostM = CurrentCostM + ConnectorScoreM(Connector);
                                if (CandidateCostM + Constants.NUMERIC_COMPARISON_TOLERANCE
                                    >= Costs[NextMask, NextIndex, NextOrientation])
                                {
                                    continue;
                                }
                                Costs[NextMask, NextIndex, NextOrientation] = CandidateCostM;
                                PreviousIndices[NextMask, NextIndex, NextOrientation] = LastIndex;
                                PreviousOrientations[NextMask, NextIndex, NextOrientation] = LastOrientation;
                            }
                        }
                    }
                }
            }

            Int32 FullMask = StateCount - 1;
            Double BestCostM = Double.PositiveInfinity;
            Int32 BestIndex = -1;
            Int32 BestOrientation = -1;
            for (Int32 RunIndex = 0; RunIndex < RunCount; RunIndex += 1)
            {
                for (Int32 Orientation = 0; Orientation < 2; Orientation += 1)
                {
                    Double CandidateCostM = Costs[FullMask, RunIndex, Orientation]
                        + AnchorConnectorCost(
                            Outbound,
                            Options[RunIndex, Orientation].ExitPose,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            Reverse: true);
                    if (CandidateCostM + Constants.NUMERIC_COMPARISON_TOLERANCE >= BestCostM) continue;
                    BestCostM = CandidateCostM;
                    BestIndex = RunIndex;
                    BestOrientation = Orientation;
                }
            }
            if (BestIndex < 0)
            {
                return CompactAdjacentCutRuns(Sequence, MinimumRadiusM, SampleSpacingM, Field);
            }

            List<(Int32 Index, Int32 Orientation)> OrderedStates =
                new List<(Int32 Index, Int32 Orientation)>();
            Int32 ReconstructMask = FullMask;
            while (BestIndex >= 0)
            {
                OrderedStates.Add((BestIndex, BestOrientation));
                Int32 PreviousIndex = PreviousIndices[
                    ReconstructMask, BestIndex, BestOrientation];
                Int32 PreviousOrientation = PreviousOrientations[
                    ReconstructMask, BestIndex, BestOrientation];
                ReconstructMask &= ~(1 << BestIndex);
                BestIndex = PreviousIndex;
                BestOrientation = PreviousOrientation;
            }
            OrderedStates.Reverse();

            List<TransitPlanner.Result> Connectors =
                new List<TransitPlanner.Result>();
            Boolean HasDirectBridge = false;
            for (Int32 Index = 1; Index < OrderedStates.Count; Index += 1)
            {
                (Int32 Index, Int32 Orientation) Previous = OrderedStates[Index - 1];
                (Int32 Index, Int32 Orientation) Next = OrderedStates[Index];
                TransitPlanner.Result Connector = Transitions[
                    Previous.Index,
                    Previous.Orientation,
                    Next.Index,
                    Next.Orientation]!;
                Connectors.Add(Connector);
                HasDirectBridge = HasDirectBridge || IsCorridorBridge(Connector);
            }
            if (!HasDirectBridge)
            {
                return CompactAdjacentCutRuns(Sequence, MinimumRadiusM, SampleSpacingM, Field);
            }

            List<RunSequencer.SequencedRun> OrderedRuns =
                new List<RunSequencer.SequencedRun>();
            for (Int32 Index = 0; Index < OrderedStates.Count; Index += 1)
            {
                (Int32 Index, Int32 Orientation) State = OrderedStates[Index];
                RunSequencer.SequencedRun Source =
                    Options[State.Index, State.Orientation];
                Boolean DirectEntry = (Index > 0) && IsCorridorBridge(Connectors[Index - 1]);
                Boolean DirectExit = (Index < Connectors.Count) && IsCorridorBridge(Connectors[Index]);
                // The bridge length is the room the two lineups have to share.
                Double EntryGapM = DirectEntry ? Connectors[Index - 1].LengthM : 0.0;
                Double ExitGapM = DirectExit ? Connectors[Index].LengthM : 0.0;
                OrderedRuns.Add(WithInternalCutPoses(
                    Source, DirectEntry, DirectExit, EntryGapM, ExitGapM));
            }
            RetieLineupBridges(
                OrderedRuns, Connectors, MinimumRadiusM, SampleSpacingM, Field);
            return BuildCutSequenceResult(OrderedRuns, Connectors);
        }

        /// <summary>Compacts only already adjacent cut fragments without changing their order.</summary>
        private static RunSequencer.Result CompactAdjacentCutRuns
            (
            RunSequencer.Result Sequence,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {

            Int32 TransitionCount = Sequence.Runs.Count - 1;
            TransitPlanner.Result?[] DirectBridges =
                new TransitPlanner.Result?[TransitionCount];
            Boolean AnyBridge = false;
            for (Int32 Index = 0; Index < TransitionCount; Index += 1)
            {
                CoveragePlanner.Run Previous = Sequence.Runs[Index].Run;
                CoveragePlanner.Run Next = Sequence.Runs[Index + 1].Run;
                TransitPlanner.Result? Bridge = TryBuildDirectCutBridge(
                    Previous, Next, SampleSpacingM, Field);
                if (Bridge == null) continue;
                DirectBridges[Index] = Bridge;
                AnyBridge = true;
            }
            if (!AnyBridge) return Sequence;

            List<RunSequencer.SequencedRun> Runs =
                new List<RunSequencer.SequencedRun>();
            for (Int32 Index = 0; Index < Sequence.Runs.Count; Index += 1)
            {
                RunSequencer.SequencedRun Source = Sequence.Runs[Index];
                Boolean DirectEntry = (Index > 0) && (DirectBridges[Index - 1] != null);
                Boolean DirectExit = (Index < TransitionCount) && (DirectBridges[Index] != null);
                Double EntryGapM = DirectEntry ? DirectBridges[Index - 1].LengthM : 0.0;
                Double ExitGapM = DirectExit ? DirectBridges[Index].LengthM : 0.0;
                Runs.Add(WithInternalCutPoses(
                    Source, DirectEntry, DirectExit, EntryGapM, ExitGapM));
            }

            List<TransitPlanner.Result> Connectors =
                new List<TransitPlanner.Result>();
            for (Int32 Index = 0; Index < TransitionCount; Index += 1)
            {
                TransitPlanner.Result Connector =
                    DirectBridges[Index] ?? Sequence.Connectors[Index];
                Connectors.Add(Connector);
            }
            RetieLineupBridges(Runs, Connectors, MinimumRadiusM, SampleSpacingM, Field);
            return BuildCutSequenceResult(Runs, Connectors);
        }

        /// <summary>
        /// Builds cut connector.
        /// </summary>
        /// <param name="Previous">The previous used by the operation.</param>
        /// <param name="Next">The next used by the operation.</param>
        /// <param name="MinimumRadiusM">The minimum radius m used by the operation.</param>
        /// <param name="SampleSpacingM">The sample spacing m used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <returns>The resulting cut connector.</returns>

        private static TransitPlanner.Result? BuildCutConnector
            (
            RunSequencer.SequencedRun Previous,
            RunSequencer.SequencedRun Next,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            TransitPlanner.Result? Direct = TryBuildDirectCutBridge(
                Previous.Run, Next.Run, SampleSpacingM, Field);
            if (Direct != null) return Direct;
            TransitPlanner.Result Strict = TransitPlanner.Connect(
                Previous.ExitPose,
                Next.EntryPose,
                MinimumRadiusM,
                SampleSpacingM,
                Field,
                EdgeAllowanceM: Field.GridSizeM);
            return Strict.Success ? Strict : null;
        }

        /// <summary>
        /// Executes the try build direct cut bridge operation.
        /// </summary>
        /// <param name="Previous">The previous used by the operation.</param>
        /// <param name="Next">The next used by the operation.</param>
        /// <param name="SampleSpacingM">The sample spacing m used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <returns>The resulting try build direct cut bridge.</returns>

        private static TransitPlanner.Result? TryBuildDirectCutBridge
            (
            CoveragePlanner.Run Previous,
            CoveragePlanner.Run Next,
            Double SampleSpacingM,
            Grid Field
            )
        {
            if (HeadingDifferenceDeg(Previous.HeadingDeg, Next.HeadingDeg)
                > CORRIDOR_HEADING_TOLERANCE_DEG) return null;
            Double DirectM = Distance(Previous.EndXy, Next.StartXy);
            if ((DirectM <= Constants.NUMERIC_COMPARISON_TOLERANCE)
                || (DirectM > CORRIDOR_GAP_TOLERANCE_CELLS * Field.GridSizeM)) return null;
            Double BridgeHeadingDeg = BearingDeg(Previous.EndXy, Next.StartXy);
            if ((HeadingDifferenceDeg(Previous.HeadingDeg, BridgeHeadingDeg)
                    > CORRIDOR_BRIDGE_HEADING_TOLERANCE_DEG)
                || (HeadingDifferenceDeg(BridgeHeadingDeg, Next.HeadingDeg)
                    > CORRIDOR_BRIDGE_HEADING_TOLERANCE_DEG)) return null;
            return BuildDirectCorridorBridge(
                Previous.EndXy, Next.StartXy, SampleSpacingM, Field);
        }

        /// <summary>
        /// Keeps a straight lineup on a blade-up piece.
        /// The lineup is clipped to half the gap so the two pieces do not run through each other.
        /// </summary>
        /// <param name="Source">The sequenced piece.</param>
        /// <param name="DirectEntry">True when a corridor bridge arrives at this piece.</param>
        /// <param name="DirectExit">True when a corridor bridge leaves this piece.</param>
        /// <param name="EntryGapM">Length of the bridge into this piece, in metres.</param>
        /// <param name="ExitGapM">Length of the bridge out of this piece, in metres.</param>
        /// <returns>The piece with a straight lineup that fits the gap.</returns>
        private static RunSequencer.SequencedRun WithInternalCutPoses
            (
            RunSequencer.SequencedRun Source,
            Boolean DirectEntry,
            Boolean DirectExit,
            Double EntryGapM,
            Double ExitGapM
            )
        {
            Double EntryKeep = Source.EntryLineupM;
            ConnectorPlanner.Pose Entry = Source.EntryPose;
            Double ExitKeep = Source.ExitLineupM;
            ConnectorPlanner.Pose Exit = Source.ExitPose;
            if (DirectEntry)
            {
                // A zero lineup here is what made the transit meet the cut on a kink.
                EntryKeep = LineupThatFits(Source.EntryLineupM, EntryGapM);
                Entry = PoseAlongRun(Source.Run, false, EntryKeep);
            }

            if (DirectExit)
            {
                ExitKeep = LineupThatFits(Source.ExitLineupM, ExitGapM);
                Exit = PoseAlongRun(Source.Run, true, ExitKeep);
            }

            return new RunSequencer.SequencedRun(
                Source.Run,
                Entry,
                Exit,
                EntryKeep,
                ExitKeep,
                Source.StartCoverageShortfallM,
                Source.EndCoverageShortfallM);
        }

        /// <summary>
        /// Straight lineup that fits in half the gap.
        /// A stored lineup of zero becomes a one-metre tangent when the gap has room for two of them.
        /// </summary>
        /// <param name="StoredM">Lineup the sequencer already chose, in metres.</param>
        /// <param name="GapM">Gap to the next piece, in metres.</param>
        /// <returns>Lineup length in metres. Zero only when the gap itself is shorter than a sample.</returns>
        private static Double LineupThatFits
            (
            Double StoredM,
            Double GapM
            )
        {
            Double Room = Math.Max(0.0, GapM * Constants.HALF_SCALE);
            // A jog shorter than two one-metre tangents is the join. Putting a
            // lineup in it moves the pose off the work end and eats the jog.
            if (Room < 1.0)
            {
                return 0.0;
            }

            // A stored zero stays a short tangent, not a machine-length spur.
            Double Preferred = StoredM > 0.05 ? StoredM : 1.0;
            return Math.Min(Preferred, Room);
        }

        /// <summary>
        /// Pose a straight lineup away from a work end, along the run heading.
        /// </summary>
        /// <param name="Run">Work the lineup belongs to.</param>
        /// <param name="AtEnd">True for the exit. False for the entry.</param>
        /// <param name="DistanceM">Lineup length in metres.</param>
        /// <returns>The lineup pose.</returns>
        private static ConnectorPlanner.Pose PoseAlongRun
            (
            CoveragePlanner.Run Run,
            Boolean AtEnd,
            Double DistanceM
            )
        {
            Double HeadingRad = Run.HeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
            Double UnitX = Math.Sin(HeadingRad);
            Double UnitY = Math.Cos(HeadingRad);
            Double Sign = AtEnd ? 1.0 : -1.0;
            Double X = AtEnd ? Run.EndXy.X : Run.StartXy.X;
            Double Y = AtEnd ? Run.EndXy.Y : Run.StartXy.Y;
            return new ConnectorPlanner.Pose(
                X + (Sign * UnitX * DistanceM),
                Y + (Sign * UnitY * DistanceM),
                Run.HeadingDeg);
        }

        /// <summary>
        /// Rebuilds a corridor bridge so it joins the lineup poses, not the work ends.
        /// The lineup is drawn separately. A bridge that still starts at the work end would double it.
        /// </summary>
        /// <param name="Runs">Pieces with the restored lineups.</param>
        /// <param name="Connectors">Bridges between those pieces. Corridor bridges are replaced.</param>
        /// <param name="MinimumRadiusM">Turning-circle radius in metres.</param>
        /// <param name="SampleSpacingM">Sample spacing in metres.</param>
        /// <param name="Field">Field the bridge must stay inside.</param>
        private static void RetieLineupBridges
            (
            List<RunSequencer.SequencedRun> Runs,
            List<TransitPlanner.Result> Connectors,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            for (Int32 Index = 0; Index < Connectors.Count; Index += 1)
            {
                if (!IsCorridorBridge(Connectors[Index]))
                {
                    continue;
                }

                ConnectorPlanner.Pose From = Runs[Index].ExitPose;
                ConnectorPlanner.Pose To = Runs[Index + 1].EntryPose;
                TransitPlanner.Result? Bridge = TangentCorridorBridge(
                    From,
                    To,
                    SampleSpacingM,
                    Field);
                if (Bridge != null)
                {
                    Connectors[Index] = Bridge;
                    continue;
                }

                if (ConnectorMeets(Connectors[Index], From, To))
                {
                    continue;
                }

                TransitPlanner.Result Strict = TransitPlanner.Connect(
                    From,
                    To,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    EdgeAllowanceM: Field.GridSizeM);
                if (Strict.Success)
                {
                    Connectors[Index] = Strict;
                }
            }
        }

        /// <summary>
        /// Builds cut sequence result.
        /// </summary>
        /// <param name="Runs">The runs used by the operation.</param>
        /// <param name="Connectors">The connectors used by the operation.</param>
        /// <returns>The resulting cut sequence result.</returns>

        private static RunSequencer.Result BuildCutSequenceResult
            (
            List<RunSequencer.SequencedRun> Runs,
            List<TransitPlanner.Result> Connectors
            )
        {
            Double ConnectorDistanceM = Connectors.Sum(Connector => Connector.LengthM);
            Double MinimumLineupM = Runs.Min(Run =>
                Math.Min(Run.EntryLineupM, Run.ExitLineupM));
            return new RunSequencer.Result(
                true, Runs, Connectors, ConnectorDistanceM,
                MinimumLineupM, String.Empty);
        }

        /// <summary>
        /// Executes the anchor connector cost operation.
        /// </summary>
        /// <param name="Anchor">The anchor used by the operation.</param>
        /// <param name="RunPose">The run pose used by the operation.</param>
        /// <param name="MinimumRadiusM">The minimum radius m used by the operation.</param>
        /// <param name="SampleSpacingM">The sample spacing m used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <param name="Reverse">The reverse used by the operation.</param>
        /// <returns>The resulting anchor connector cost.</returns>

        private static Double AnchorConnectorCost
            (
            ConnectorPlanner.Pose? Anchor,
            ConnectorPlanner.Pose RunPose,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            Boolean Reverse = false
            )
        {
            if (!Anchor.HasValue) return 0.0;
            TransitPlanner.Result Connector = Reverse
                ? TransitPlanner.Connect(
                    RunPose, Anchor.Value, MinimumRadiusM, SampleSpacingM, Field,
                    EdgeAllowanceM: Field.GridSizeM)
                : TransitPlanner.Connect(
                    Anchor.Value, RunPose, MinimumRadiusM, SampleSpacingM, Field,
                    EdgeAllowanceM: Field.GridSizeM);
            return Connector.Success ? ConnectorScoreM(Connector) : Double.PositiveInfinity;
        }

        /// <summary>
        /// Executes the connector score m operation.
        /// </summary>
        /// <param name="Connector">The connector used by the operation.</param>
        /// <returns>The resulting connector score m.</returns>

        private static Double ConnectorScoreM
            (
            TransitPlanner.Result Connector
            ) => Connector.LengthM + (Connector.OperatorAlignmentRequired
                ? MANUAL_CONNECTOR_PENALTY_M
                : 0.0);

        /// <summary>
        /// Determines whether corridor bridge.
        /// </summary>
        /// <param name="Connector">The connector used by the operation.</param>
        /// <returns>True when corridor bridge; otherwise false.</returns>

        private static Boolean IsCorridorBridge
            (
            TransitPlanner.Result Connector
            ) => Connector.Mode.Contains("CORRIDOR_BRIDGE", StringComparison.Ordinal);

        /// <summary>
        /// Keeps the last fill's exit lineup.
        /// The grade turn starts after that straight. The old body parked the turn on the work end.
        /// </summary>
        /// <param name="Sequence">Fill sequence whose last exit is left as sequenced.</param>
        /// <returns>The same sequence.</returns>
        private static RunSequencer.Result StopFinalRunAtWorkEnd
            (
            RunSequencer.Result Sequence
            )
        {
            return Sequence;
        }

        /// <summary>
        /// Converts aligned fragments from one route into a continuous fill corridor.
        /// Only the first work fragment retains an entry lineup; internal fragments
        /// are connected directly at blade-up work endpoints and the final exit is
        /// reserved for the single fill-to-grade turnaround.
        /// </summary>
        static public RunSequencer.Result BuildContinuousFillSequence
            (
            RunSequencer.Result Sequence,
            ConnectorPlanner.Pose? Inbound,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            if (Sequence == null) throw new ArgumentNullException(nameof(Sequence));
            if (!Sequence.Success || (Sequence.Runs.Count <= 1))
            {
                return Sequence.Runs.Count == 0
                    ? Sequence
                    : RetreatFinalFillForGradeTurn(
                        StopFinalRunAtWorkEnd(Sequence),
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field);
            }
            Sequence = RepackFillEnvelope(
                Sequence,
                Inbound,
                MinimumRadiusM,
                SampleSpacingM,
                Field);
            if (Sequence.Runs.Count <= 1)
            {
                return RetreatFinalFillForGradeTurn(
                    StopFinalRunAtWorkEnd(Sequence),
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field);
            }
            if (UsesCorridorBridges(Sequence))
            {
                return RetreatFinalFillForGradeTurn(
                    Sequence, MinimumRadiusM, SampleSpacingM, Field);
            }

            Double PreferredLineupM = Sequence.Runs.Max(Run => Math.Max(
                Run.EntryLineupM,
                Run.ExitLineupM));
            Sequence = MergeNestedFillFragments(
                Sequence,
                Inbound,
                PreferredLineupM,
                MinimumRadiusM,
                SampleSpacingM,
                Field);
            if (Sequence.Runs.Count <= 1)
            {
                return RetreatFinalFillForGradeTurn(
                    StopFinalRunAtWorkEnd(Sequence),
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field);
            }

            if (Inbound.HasValue)
            {
                RunSequencer.Result LoadedAwareSequence =
                    RunSequencer.Optimize(
                        Sequence.Runs.Select(Run => Run.Run).ToList(),
                        Inbound,
                        null,
                        PreferredLineupM,
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field,
                        AvoidLoadedRunOverlap: true);
                if (LoadedAwareSequence.Success)
                {
                    Sequence = LoadedAwareSequence;
                }
            }

            RunSequencer.Result? Best = null;
            Double BestScoreM = Double.PositiveInfinity;
            Double FirstHeadingDeg = Sequence.Runs[0].Run.HeadingDeg;
            for (Int32 DirectionIndex = 0; DirectionIndex < 2; DirectionIndex += 1)
            {
                Double DirectionDeg = (FirstHeadingDeg + (Constants.DEGREES_PER_HALF_TURN * DirectionIndex)) % Constants.DEGREES_PER_TURN;
                if (!TryBuildCorridorCandidate(
                    Sequence,
                    Inbound,
                    DirectionDeg,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    out RunSequencer.Result Candidate,
                    out Double ScoreM))
                {
                    continue;
                }
                if (ScoreM + Constants.NUMERIC_COMPARISON_TOLERANCE < BestScoreM)
                {
                    Best = Candidate;
                    BestScoreM = ScoreM;
                }
            }
            return Best ?? RetreatFinalFillForGradeTurn(
                StopFinalRunAtWorkEnd(Sequence),
                MinimumRadiusM,
                SampleSpacingM,
                Field);
        }

        /// <summary>
        /// Converts close-proximity fragments into an oriented blade-width fill
        /// envelope. Allocation ownership stays on the original cells while the
        /// longer blade-down centerline represents temporary placement that the
        /// mandatory reverse grade redistributes to the final surface.
        /// </summary>
        private static RunSequencer.Result RepackFillEnvelope
            (
            RunSequencer.Result Sequence,
            ConnectorPlanner.Pose? Inbound,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            if (!Sequence.Success
                || (Sequence.Runs.Count < FILL_ENVELOPE_MINIMUM_FRAGMENT_COUNT))
            {
                return Sequence;
            }
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                Sequence.Runs.SelectMany(Run => Run.Run.Cells).ToList();
            Double OriginalWorkM = Sequence.Runs.Sum(Run => Run.Run.LengthM);
            FieldEdgePolicy EdgePolicy = new FieldEdgePolicy(
                Field, Field.GridSizeM);
            RunSequencer.Result? Best = null;
            Double BestScoreM = Double.PositiveInfinity;
            Double BestHeadingDeg = Double.PositiveInfinity;
            List<(Double HeadingDeg, CoveragePlanner.PlanResult Envelope,
                Double ProxyScoreM)> Candidates =
                new List<(Double HeadingDeg, CoveragePlanner.PlanResult Envelope,
                    Double ProxyScoreM)>();
            foreach (Double HeadingDeg in FillEnvelopeCandidateHeadings(
                Cells, Sequence, EdgePolicy))
            {
                if (!Cells.All(Entry => EdgePolicy.IsParallelToEdge(
                    Entry.Cell, HeadingDeg, 7.5)))
                {
                    continue;
                }
                CoveragePlanner.PlanResult Envelope =
                    CoveragePlanner.BuildFillEnvelopeCandidate(
                        Cells,
                        Field,
                        Field.GridSizeM,
                        HeadingDeg,
                        FILL_ENVELOPE_MAX_ALONG_GAP_CELLS);
                if ((Envelope.Runs.Count >= Sequence.Runs.Count)
                    || (Envelope.WorkDistanceM > OriginalWorkM
                        * FILL_ENVELOPE_MAX_WORK_INFLATION)
                    || (Envelope.MaximumLateralErrorM
                        > (Constants.HALF_SCALE * Field.GridSizeM) + Constants.NUMERIC_COMPARISON_TOLERANCE))
                {
                    continue;
                }
                Double ProxyScoreM = 2.0 * (Envelope.WorkDistanceM
                    + Envelope.ConnectorDistanceM
                    + (Envelope.Runs.Count * Sequence.MinimumLineupM));
                Candidates.Add((HeadingDeg, Envelope, ProxyScoreM));
            }
            foreach ((Double HeadingDeg, CoveragePlanner.PlanResult Envelope,
                Double ProxyScoreM) Candidate in Candidates
                    .OrderBy(Candidate => Candidate.ProxyScoreM)
                    .ThenBy(Candidate => Candidate.Envelope.Runs.Count)
                    .ThenBy(Candidate => Candidate.HeadingDeg)
                    .Take(FILL_ENVELOPE_SEQUENCE_CANDIDATE_LIMIT))
            {
                Double HeadingDeg = Candidate.HeadingDeg;
                CoveragePlanner.PlanResult Envelope = Candidate.Envelope;
                RunSequencer.Result Repacked = RunSequencer.Optimize(
                    Envelope.Runs,
                    Inbound,
                    null,
                    Sequence.MinimumLineupM,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    AvoidLoadedRunOverlap: true);
                if (!Repacked.Success) continue;
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> RepackedCells =
                    Repacked.Runs.SelectMany(Run => Run.Run.Cells).ToList();
                if (!CoveragePlanner.ConservesAllocation(Cells, RepackedCells))
                {
                    continue;
                }
                RunSequencer.Result Prepared;
                if (Repacked.Runs.Count <= 1)
                {
                    Prepared = RetreatFinalFillForGradeTurn(
                        StopFinalRunAtWorkEnd(Repacked),
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field);
                }
                else
                {
                    RunSequencer.Result? BestCorridor = null;
                    Double BestCorridorScoreM = Double.PositiveInfinity;
                    for (Int32 DirectionIndex = 0;
                        DirectionIndex < 2;
                        DirectionIndex += 1)
                    {
                        Double DirectionDeg = (HeadingDeg
                            + (Constants.DEGREES_PER_HALF_TURN * DirectionIndex)) % Constants.DEGREES_PER_TURN;
                        if (TryBuildCorridorCandidate(
                            Repacked,
                            Inbound,
                            DirectionDeg,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            out RunSequencer.Result Corridor,
                            out Double CorridorScoreM)
                            && (CorridorScoreM + Constants.NUMERIC_COMPARISON_TOLERANCE < BestCorridorScoreM))
                        {
                            BestCorridor = Corridor;
                            BestCorridorScoreM = CorridorScoreM;
                        }
                    }
                    Prepared = BestCorridor
                        ?? RetreatFinalFillForGradeTurn(
                            StopFinalRunAtWorkEnd(Repacked),
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field);
                }
                Prepared = RetreatFinalFillForGradeTurn(
                    Prepared, MinimumRadiusM, SampleSpacingM, Field);
                if (!SupportsPreparedGradeReturn(
                    Prepared,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    out _))
                {
                    continue;
                }
                Double LineupDistanceM = Prepared.Runs.Sum(Run =>
                    Run.EntryLineupM + Run.ExitLineupM);
                Double ManualPenaltyM = Prepared.Connectors.Sum(Connector =>
                    Connector.ManualAssistDistanceM > Constants.NUMERIC_COMPARISON_TOLERANCE
                        ? MANUAL_CONNECTOR_PENALTY_M
                            + Connector.ManualAssistDistanceM
                        : 0.0);
                // Fill and reverse grade both traverse the envelope.  Include
                // lineups and inter-run movement so a very long one-run box does
                // not beat a shorter, better-oriented multi-run envelope merely
                // because its run count is smaller.
                Double ScoreM = 2.0 * (Envelope.WorkDistanceM
                    + Prepared.ConnectorDistanceM
                    + LineupDistanceM)
                    + ManualPenaltyM;
                if ((ScoreM + Constants.NUMERIC_COMPARISON_TOLERANCE < BestScoreM)
                    || ((Math.Abs(ScoreM - BestScoreM) <= Constants.NUMERIC_COMPARISON_TOLERANCE)
                        && (HeadingDeg < BestHeadingDeg)))
                {
                    Best = Prepared;
                    BestScoreM = ScoreM;
                    BestHeadingDeg = HeadingDeg;
                }
            }
            return Best ?? RepackFillEnvelopeComponents(
                Sequence,
                Cells,
                Inbound,
                OriginalWorkM,
                MinimumRadiusM,
                SampleSpacingM,
                Field,
                EdgePolicy);
        }

        /// <summary>
        /// Compacts separate close-proximity components independently.  This keeps
        /// an isolated difficult cell from forcing a poor common heading on a dense
        /// neighboring comb, while still sequencing and grading the exact union.
        /// </summary>
        private static RunSequencer.Result RepackFillEnvelopeComponents
            (
            RunSequencer.Result Sequence,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            ConnectorPlanner.Pose? Inbound,
            Double OriginalWorkM,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            FieldEdgePolicy EdgePolicy
            )
        {
            List<HashSet<(Int32 Bx, Int32 By)>> Components =
                BuildFillEnvelopeComponents(Cells);
            if (Components.Count <= 1) return Sequence;

            Dictionary<(Int32 Bx, Int32 By), Int32> ComponentByCell =
                new Dictionary<(Int32 Bx, Int32 By), Int32>();
            for (Int32 ComponentIndex = 0;
                ComponentIndex < Components.Count;
                ComponentIndex += 1)
            {
                foreach ((Int32 Bx, Int32 By) Cell in Components[ComponentIndex])
                {
                    ComponentByCell[Cell] = ComponentIndex;
                }
            }
            List<List<RunSequencer.SequencedRun>> RunsByComponent =
                Enumerable.Range(0, Components.Count)
                    .Select(_ => new List<RunSequencer.SequencedRun>())
                    .ToList();
            foreach (RunSequencer.SequencedRun Run in Sequence.Runs)
            {
                if (Run.Run.Cells.Count == 0) return Sequence;
                Int32 ComponentIndex = ComponentByCell[Run.Run.Cells[0].Cell];
                if (Run.Run.Cells.Any(Entry =>
                    ComponentByCell[Entry.Cell] != ComponentIndex))
                {
                    return Sequence;
                }
                RunsByComponent[ComponentIndex].Add(Run);
            }

            List<CoveragePlanner.Run> ReplacementRuns =
                new List<CoveragePlanner.Run>();
            Boolean Changed = false;
            for (Int32 ComponentIndex = 0;
                ComponentIndex < Components.Count;
                ComponentIndex += 1)
            {
                List<RunSequencer.SequencedRun> ComponentRuns =
                    RunsByComponent[ComponentIndex];
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> ComponentCells =
                    Cells.Where(Entry =>
                        ComponentByCell[Entry.Cell] == ComponentIndex).ToList();
                if (ComponentRuns.Count < FILL_ENVELOPE_MINIMUM_FRAGMENT_COUNT)
                {
                    ReplacementRuns.AddRange(ComponentRuns.Select(Run => Run.Run));
                    continue;
                }
                Double ComponentWorkM =
                    ComponentRuns.Sum(Run => Run.Run.LengthM);
                RunSequencer.Result ComponentSequence =
                    new RunSequencer.Result(
                        true,
                        ComponentRuns,
                        new List<TransitPlanner.Result>(),
                        0.0,
                        Sequence.MinimumLineupM,
                        String.Empty);
                CoveragePlanner.PlanResult? BestEnvelope =
                    FillEnvelopeCandidateHeadings(
                        ComponentCells, ComponentSequence, EdgePolicy)
                    .Where(HeadingDeg => ComponentCells.All(Entry =>
                        EdgePolicy.IsParallelToEdge(
                            Entry.Cell, HeadingDeg, 7.5)))
                    .Select(HeadingDeg =>
                        CoveragePlanner.BuildFillEnvelopeCandidate(
                            ComponentCells,
                            Field,
                            Field.GridSizeM,
                            HeadingDeg,
                            FILL_ENVELOPE_MAX_ALONG_GAP_CELLS))
                    .Where(Envelope =>
                        Envelope.Runs.Count < ComponentRuns.Count
                        && Envelope.WorkDistanceM <= ComponentWorkM
                            * FILL_ENVELOPE_MAX_WORK_INFLATION
                        && Envelope.MaximumLateralErrorM
                            <= (Constants.HALF_SCALE * Field.GridSizeM) + Constants.NUMERIC_COMPARISON_TOLERANCE)
                    .OrderBy(Envelope => 2.0 * (
                        Envelope.WorkDistanceM
                        + Envelope.ConnectorDistanceM
                        + (Envelope.Runs.Count * Sequence.MinimumLineupM)))
                    .ThenBy(Envelope => Envelope.Runs.Count)
                    .ThenBy(Envelope => Envelope.HeadingDeg)
                    .FirstOrDefault();
                if (BestEnvelope == null)
                {
                    ReplacementRuns.AddRange(ComponentRuns.Select(Run => Run.Run));
                    continue;
                }
                ReplacementRuns.AddRange(BestEnvelope.Runs);
                Changed = true;
            }
            if (!Changed || (ReplacementRuns.Count >= Sequence.Runs.Count))
            {
                return Sequence;
            }
            Double ReplacementWorkM =
                ReplacementRuns.Sum(Run => Run.LengthM);
            if (ReplacementWorkM > OriginalWorkM
                * FILL_ENVELOPE_MAX_WORK_INFLATION)
            {
                return Sequence;
            }
            RunSequencer.Result Repacked = RunSequencer.Optimize(
                ReplacementRuns,
                Inbound,
                null,
                Sequence.MinimumLineupM,
                MinimumRadiusM,
                SampleSpacingM,
                Field,
                AvoidLoadedRunOverlap: true);
            if (!Repacked.Success) return Sequence;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> RepackedCells =
                Repacked.Runs.SelectMany(Run => Run.Run.Cells).ToList();
            if (!CoveragePlanner.ConservesAllocation(Cells, RepackedCells))
            {
                return Sequence;
            }
            RunSequencer.Result Prepared = RetreatFinalFillForGradeTurn(
                StopFinalRunAtWorkEnd(Repacked),
                MinimumRadiusM,
                SampleSpacingM,
                Field);
            return SupportsPreparedGradeReturn(
                Prepared,
                MinimumRadiusM,
                SampleSpacingM,
                Field,
                out _)
                ? Prepared
                : Sequence;
        }

        /// <summary>Builds connected components of allocation cells within the bounded gap.</summary>
        private static List<HashSet<(Int32 Bx, Int32 By)>> BuildFillEnvelopeComponents
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Remaining =
                Cells.Select(Entry => Entry.Cell).ToHashSet();
            List<HashSet<(Int32 Bx, Int32 By)>> Components =
                new List<HashSet<(Int32 Bx, Int32 By)>>();
            Double MaximumDistanceCells =
                FILL_ENVELOPE_MAX_ALONG_GAP_CELLS + 1.0;
            Double MaximumDistanceSquared =
                MaximumDistanceCells * MaximumDistanceCells;
            while (Remaining.Count > 0)
            {
                (Int32 Bx, Int32 By) Seed = Remaining.First();
                Remaining.Remove(Seed);
                HashSet<(Int32 Bx, Int32 By)> Component =
                    new HashSet<(Int32 Bx, Int32 By)> { Seed };
                Queue<(Int32 Bx, Int32 By)> Pending =
                    new Queue<(Int32 Bx, Int32 By)>();
                Pending.Enqueue(Seed);
                while (Pending.Count > 0)
                {
                    (Int32 Bx, Int32 By) Current = Pending.Dequeue();
                    List<(Int32 Bx, Int32 By)> Neighbors = Remaining
                        .Where(Candidate =>
                        {
                            Double Dx = Candidate.Bx - Current.Bx;
                            Double Dy = Candidate.By - Current.By;
                            return ((Dx * Dx) + (Dy * Dy))
                                <= MaximumDistanceSquared + Constants.NUMERIC_COMPARISON_TOLERANCE;
                        })
                        .ToList();
                    foreach ((Int32 Bx, Int32 By) Neighbor in Neighbors)
                    {
                        Remaining.Remove(Neighbor);
                        Component.Add(Neighbor);
                        Pending.Enqueue(Neighbor);
                    }
                }
                Components.Add(Component);
            }
            return Components;
        }

        /// <summary>
        /// Derives envelope axes from the allocation rather than assuming cardinal
        /// travel.  Principal axes describe the overall cluster; short pair links
        /// describe the dominant directions of its close-proximity concave shape.
        /// Existing run and mandatory edge headings remain candidates.
        /// </summary>
        private static List<Double> FillEnvelopeCandidateHeadings
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            RunSequencer.Result Sequence,
            FieldEdgePolicy EdgePolicy
            )
        {
            List<Double> Headings = new List<Double>();
            Action<Double> AddHeading = HeadingDeg =>
            {
                Double Normalized = NormalizeAxialHeading(HeadingDeg);
                if (!Headings.Any(Existing =>
                    FieldEdgePolicy.AxialHeadingDifferenceDeg(
                        Existing, Normalized) <= Constants.QUARTER_SCALE))
                {
                    Headings.Add(Normalized);
                }
            };
            foreach (RunSequencer.SequencedRun Run in Sequence.Runs)
            {
                AddHeading(Run.Run.HeadingDeg);
            }

            Double MeanX = Cells.Average(Entry => (Double)Entry.Cell.Bx);
            Double MeanY = Cells.Average(Entry => (Double)Entry.Cell.By);
            Double CovarianceXx = 0.0;
            Double CovarianceXy = 0.0;
            Double CovarianceYy = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Double Dx = Entry.Cell.Bx - MeanX;
                Double Dy = Entry.Cell.By - MeanY;
                CovarianceXx += Dx * Dx;
                CovarianceXy += Dx * Dy;
                CovarianceYy += Dy * Dy;
            }
            if ((CovarianceXx + CovarianceYy) > Constants.NUMERIC_COMPARISON_TOLERANCE)
            {
                Double MajorAxisFromXRad = Constants.HALF_SCALE * Math.Atan2(
                    2.0 * CovarianceXy,
                    CovarianceXx - CovarianceYy);
                Double MajorHeadingDeg = Math.Atan2(
                    Math.Cos(MajorAxisFromXRad),
                    Math.Sin(MajorAxisFromXRad)) * Constants.DEGREES_PER_HALF_TURN / Math.PI;
                AddHeading(MajorHeadingDeg);
                AddHeading(MajorHeadingDeg + 90.0);
            }

            Int32 BinCount = (Int32)Math.Round(
                Constants.DEGREES_PER_HALF_TURN / FILL_ENVELOPE_HEADING_BIN_DEG);
            Double[] BinWeights = new Double[BinCount];
            Double[] BinSinTwice = new Double[BinCount];
            Double[] BinCosTwice = new Double[BinCount];
            Double MaximumPairDistanceCells =
                FILL_ENVELOPE_MAX_ALONG_GAP_CELLS + 1.0;
            for (Int32 First = 0; First < Cells.Count; First += 1)
            {
                for (Int32 Second = First + 1; Second < Cells.Count; Second += 1)
                {
                    Double Dx = Cells[Second].Cell.Bx - Cells[First].Cell.Bx;
                    Double Dy = Cells[Second].Cell.By - Cells[First].Cell.By;
                    Double DistanceCells = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                    if ((DistanceCells <= Constants.NUMERIC_COMPARISON_TOLERANCE)
                        || (DistanceCells > MaximumPairDistanceCells))
                    {
                        continue;
                    }
                    Double HeadingDeg = NormalizeAxialHeading(
                        Math.Atan2(Dx, Dy) * Constants.DEGREES_PER_HALF_TURN / Math.PI);
                    Int32 Bin = (Int32)Math.Floor(
                        (HeadingDeg + (Constants.HALF_SCALE * FILL_ENVELOPE_HEADING_BIN_DEG))
                            / FILL_ENVELOPE_HEADING_BIN_DEG) % BinCount;
                    Double Weight = 1.0 / DistanceCells;
                    Double TwiceRad = 2.0 * HeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
                    BinWeights[Bin] += Weight;
                    BinSinTwice[Bin] += Weight * Math.Sin(TwiceRad);
                    BinCosTwice[Bin] += Weight * Math.Cos(TwiceRad);
                }
            }
            foreach (Int32 Bin in Enumerable.Range(0, BinCount)
                .Where(Index => BinWeights[Index] > 0.0)
                .OrderByDescending(Index => BinWeights[Index])
                .ThenBy(Index => Index)
                .Take(FILL_ENVELOPE_PROXIMITY_HEADING_LIMIT))
            {
                AddHeading(Constants.HALF_SCALE * Math.Atan2(
                    BinSinTwice[Bin],
                    BinCosTwice[Bin]) * Constants.DEGREES_PER_HALF_TURN / Math.PI);
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (EdgePolicy.TryGetParallelHeadingDeg(
                    Entry.Cell, out Double EdgeHeadingDeg))
                {
                    AddHeading(EdgeHeadingDeg);
                }
            }
            return Headings.OrderBy(HeadingDeg => HeadingDeg).ToList();
        }

        /// <summary>Normalizes an undirected compass heading to [0, 180).</summary>
        private static Double NormalizeAxialHeading
            (
            Double HeadingDeg
            ) => ((HeadingDeg % Constants.DEGREES_PER_HALF_TURN) + Constants.DEGREES_PER_HALF_TURN) % Constants.DEGREES_PER_HALF_TURN;

        /// <summary>
        /// Stops the final fill early only when needed to leave enough forward
        /// clearance for the mandatory turn into reverse-direction grading.
        /// </summary>
        private static RunSequencer.Result RetreatFinalFillForGradeTurn
            (
            RunSequencer.Result Sequence,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            if (!Sequence.Success || (Sequence.Runs.Count == 0)) return Sequence;
            List<RunSequencer.SequencedRun> Runs =
                new List<RunSequencer.SequencedRun>(Sequence.Runs);
            RunSequencer.SequencedRun Original =
                Runs[Runs.Count - 1];
            Double MinimumWorkM = Math.Max(
                Constants.HALF_SCALE * Field.GridSizeM,
                SampleSpacingM);
            Double MaximumRetreatM = Math.Max(
                0.0,
                Original.Run.LengthM - MinimumWorkM);
            Double StepM = Math.Min(SampleSpacingM, Constants.HALF_SCALE * Field.GridSizeM);
            Double HeadingRad = Original.Run.HeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
            Double UnitX = Math.Sin(HeadingRad);
            Double UnitY = Math.Cos(HeadingRad);
            for (Double RetreatM = 0.0;
                RetreatM <= MaximumRetreatM + Constants.NUMERIC_COMPARISON_TOLERANCE;
                RetreatM += StepM)
            {
                Double CandidateRetreatM = Math.Min(RetreatM, MaximumRetreatM);
                (Double X, Double Y) End = (
                    Original.Run.EndXy.X - (UnitX * CandidateRetreatM),
                    Original.Run.EndXy.Y - (UnitY * CandidateRetreatM));
                // Prefer a straight past the dump. Fall back to the work end only when the bulb will not fit.
                Double PreferredExitM = Original.ExitLineupM > 0.05
                    ? Original.ExitLineupM
                    : SmallLoadRules.EquipmentLengthM;
                Double[] ExitKeeps = new Double[] { PreferredExitM, 0.0 };
                foreach (Double ExitKeep in ExitKeeps)
                {
                    ConnectorPlanner.Pose FillExit =
                        new ConnectorPlanner.Pose(
                            End.X + (UnitX * ExitKeep),
                            End.Y + (UnitY * ExitKeep),
                            Original.Run.HeadingDeg);
                    ConnectorPlanner.Pose GradeEntry =
                        new ConnectorPlanner.Pose(
                            FillExit.X,
                            FillExit.Y,
                            Original.Run.HeadingDeg + Constants.DEGREES_PER_HALF_TURN);
                    TransitPlanner.Result GradeTurn =
                        TransitPlanner.Connect(
                            FillExit,
                            GradeEntry,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            EdgeAllowanceM: Field.GridSizeM,
                            AllowForwardDetour: true);
                    if (!GradeTurn.Success)
                    {
                        continue;
                    }

                    CoveragePlanner.Run RetreatedRun =
                        new CoveragePlanner.Run(
                            Original.Run.Cells,
                            Original.Run.StartXy,
                            End,
                            Original.Run.HeadingDeg,
                            Original.Run.MaximumLateralErrorM,
                            Original.Run.DrivePoints);
                    Runs[Runs.Count - 1] =
                        new RunSequencer.SequencedRun(
                            RetreatedRun,
                            Original.EntryPose,
                            FillExit,
                            Original.EntryLineupM,
                            ExitKeep,
                            Original.StartCoverageShortfallM,
                            Original.EndCoverageShortfallM + CandidateRetreatM);
                    return new RunSequencer.Result(
                        true,
                        Runs,
                        Sequence.Connectors,
                        Sequence.ConnectorDistanceM,
                        Sequence.MinimumLineupM,
                        String.Empty);
                }

                if (CandidateRetreatM >= MaximumRetreatM - Constants.NUMERIC_COMPARISON_TOLERANCE) break;
            }
            return Sequence;
        }

        /// <summary>
        /// Absorbs a one-cell fill fragment whose complete centerline lies inside the
        /// blade-width corridor of a longer parallel run. The retained centerline is
        /// shifted halfway toward the fragment so one pass covers both allocations;
        /// this prevents an embedded sliver from forcing a loop before fill and again
        /// before reverse grading.
        /// </summary>
        private static RunSequencer.Result MergeNestedFillFragments
            (
            RunSequencer.Result Sequence,
            ConnectorPlanner.Pose? Inbound,
            Double PreferredLineupM,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            List<RunSequencer.SequencedRun> Runs =
                new List<RunSequencer.SequencedRun>(Sequence.Runs);
            Boolean Changed = false;
            while (true)
            {
                Int32 FragmentIndex = -1;
                Int32 HostIndex = -1;
                RunSequencer.SequencedRun? Merged = null;
                for (Int32 ShortIndex = 0; ShortIndex < Runs.Count; ShortIndex += 1)
                {
                    RunSequencer.SequencedRun Fragment = Runs[ShortIndex];
                    if (Fragment.Run.LengthM
                        > NESTED_FILL_FRAGMENT_MAX_LENGTH_CELLS * Field.GridSizeM)
                    {
                        continue;
                    }
                    for (Int32 LongIndex = 0; LongIndex < Runs.Count; LongIndex += 1)
                    {
                        if (LongIndex == ShortIndex) continue;
                        RunSequencer.SequencedRun Host = Runs[LongIndex];
                        if (Host.Run.LengthM
                            < Fragment.Run.LengthM + (2.0 * Field.GridSizeM))
                        {
                            continue;
                        }
                        if (!TryMergeNestedFillFragment(
                            Host,
                            Fragment,
                            PreferredLineupM,
                            MinimumRadiusM,
                            SampleSpacingM,
                            Field,
                            out RunSequencer.SequencedRun Candidate))
                        {
                            continue;
                        }
                        FragmentIndex = ShortIndex;
                        HostIndex = LongIndex;
                        Merged = Candidate;
                        break;
                    }
                    if (Merged != null) break;
                }
                if ((Merged == null) || (FragmentIndex < 0) || (HostIndex < 0)) break;
                Runs[HostIndex] = Merged;
                Runs.RemoveAt(FragmentIndex);
                Changed = true;
            }
            if (!Changed) return Sequence;
            RunSequencer.Result Optimized =
                RunSequencer.Optimize(
                    Runs.Select(Run => Run.Run).ToList(),
                    Inbound,
                    null,
                    PreferredLineupM,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    AvoidLoadedRunOverlap: true);
            return Optimized.Success ? Optimized : Sequence;
        }

        /// <summary>Builds one blade-width merge of a nested parallel fragment.</summary>
        private static Boolean TryMergeNestedFillFragment
            (
            RunSequencer.SequencedRun Host,
            RunSequencer.SequencedRun Fragment,
            Double PreferredLineupM,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            out RunSequencer.SequencedRun Merged
            )
        {
            Merged = Host;
            Double HeadingDifference = HeadingDifferenceDeg(
                Host.Run.HeadingDeg,
                Fragment.Run.HeadingDeg);
            if (Math.Min(HeadingDifference, Constants.DEGREES_PER_HALF_TURN - HeadingDifference)
                > CORRIDOR_HEADING_TOLERANCE_DEG)
            {
                return false;
            }
            Double Dx = Host.Run.EndXy.X - Host.Run.StartXy.X;
            Double Dy = Host.Run.EndXy.Y - Host.Run.StartXy.Y;
            Double LengthSquaredM = (Dx * Dx) + (Dy * Dy);
            if (LengthSquaredM <= Constants.NUMERIC_COMPARISON_TOLERANCE) return false;
            Double StartFraction = ((Fragment.Run.StartXy.X - Host.Run.StartXy.X) * Dx
                + (Fragment.Run.StartXy.Y - Host.Run.StartXy.Y) * Dy)
                / LengthSquaredM;
            Double EndFraction = ((Fragment.Run.EndXy.X - Host.Run.StartXy.X) * Dx
                + (Fragment.Run.EndXy.Y - Host.Run.StartXy.Y) * Dy)
                / LengthSquaredM;
            if ((StartFraction < -Constants.GEOMETRY_COMPARISON_TOLERANCE) || (StartFraction > 1.0 + Constants.GEOMETRY_COMPARISON_TOLERANCE)
                || (EndFraction < -Constants.GEOMETRY_COMPARISON_TOLERANCE) || (EndFraction > 1.0 + Constants.GEOMETRY_COMPARISON_TOLERANCE))
            {
                return false;
            }
            Double MaximumOffsetM = NESTED_FILL_FRAGMENT_MAX_OFFSET_CELLS
                * Field.GridSizeM;
            if ((PointToSegmentDistanceM(
                    Fragment.Run.StartXy, Host.Run.StartXy, Host.Run.EndXy)
                    > MaximumOffsetM)
                || (PointToSegmentDistanceM(
                    Fragment.Run.EndXy, Host.Run.StartXy, Host.Run.EndXy)
                    > MaximumOffsetM))
            {
                return false;
            }

            (Double X, Double Y) FragmentMidpoint = (
                Constants.HALF_SCALE * (Fragment.Run.StartXy.X + Fragment.Run.EndXy.X),
                Constants.HALF_SCALE * (Fragment.Run.StartXy.Y + Fragment.Run.EndXy.Y));
            Double MidpointFraction = ((FragmentMidpoint.X - Host.Run.StartXy.X) * Dx
                + (FragmentMidpoint.Y - Host.Run.StartXy.Y) * Dy)
                / LengthSquaredM;
            (Double X, Double Y) Projection = (
                Host.Run.StartXy.X + (MidpointFraction * Dx),
                Host.Run.StartXy.Y + (MidpointFraction * Dy));
            Double ShiftX = Constants.HALF_SCALE * (FragmentMidpoint.X - Projection.X);
            Double ShiftY = Constants.HALF_SCALE * (FragmentMidpoint.Y - Projection.Y);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Host.Run.Cells);
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Cell
                in Fragment.Run.Cells)
            {
                if (!Cells.Any(Existing => Existing.Cell == Cell.Cell)) Cells.Add(Cell);
            }
            CoveragePlanner.Run Combined =
                new CoveragePlanner.Run(
                    Cells,
                    (Host.Run.StartXy.X + ShiftX, Host.Run.StartXy.Y + ShiftY),
                    (Host.Run.EndXy.X + ShiftX, Host.Run.EndXy.Y + ShiftY),
                    Host.Run.HeadingDeg,
                    Math.Max(Host.Run.MaximumLateralErrorM,
                        Fragment.Run.MaximumLateralErrorM),
                    Host.Run.DrivePoints);
            Merged = RunSequencer.Prepare(
                Combined,
                PreferredLineupM,
                MinimumRadiusM,
                SampleSpacingM,
                Field);
            return Merged.Run.LengthM > Constants.NUMERIC_COMPARISON_TOLERANCE;
        }

        /// <summary>Builds one consistently oriented, projection-ordered corridor candidate.</summary>
        private static Boolean TryBuildCorridorCandidate
            (
            RunSequencer.Result Sequence,
            ConnectorPlanner.Pose? Inbound,
            Double DirectionDeg,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            out RunSequencer.Result Candidate,
            out Double ScoreM
            )
        {
            Candidate = Sequence;
            ScoreM = Double.PositiveInfinity;
            Double DirectionRad = DirectionDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
            Double UnitX = Math.Sin(DirectionRad);
            Double UnitY = Math.Cos(DirectionRad);
            Double PerpendicularX = UnitY;
            Double PerpendicularY = -UnitX;
            List<RunSequencer.SequencedRun> Oriented =
                new List<RunSequencer.SequencedRun>();
            foreach (RunSequencer.SequencedRun Source in Sequence.Runs)
            {
                RunSequencer.SequencedRun Run =
                    HeadingDifferenceDeg(Source.Run.HeadingDeg, DirectionDeg) <= 90.0
                        ? Source
                        : ReverseSequencedRun(Source);
                if (HeadingDifferenceDeg(Run.Run.HeadingDeg, DirectionDeg)
                    > CORRIDOR_HEADING_TOLERANCE_DEG)
                {
                    return false;
                }
                Oriented.Add(Run);
            }
            Oriented.Sort((Left, Right) => Projection(
                Left.Run.StartXy, UnitX, UnitY).CompareTo(Projection(
                    Right.Run.StartXy, UnitX, UnitY)));

            CoveragePlanner.Run Reference = Oriented[0].Run;
            Double ReferenceLateralM = Projection((
                Constants.HALF_SCALE * (Reference.StartXy.X + Reference.EndXy.X),
                Constants.HALF_SCALE * (Reference.StartXy.Y + Reference.EndXy.Y)),
                PerpendicularX,
                PerpendicularY);
            foreach (RunSequencer.SequencedRun Run in Oriented)
            {
                Double LateralM = Projection((
                    Constants.HALF_SCALE * (Run.Run.StartXy.X + Run.Run.EndXy.X),
                    Constants.HALF_SCALE * (Run.Run.StartXy.Y + Run.Run.EndXy.Y)),
                    PerpendicularX,
                    PerpendicularY);
                if (Math.Abs(LateralM - ReferenceLateralM)
                    > WORK_LANE_SHIFT_LATERAL_TOLERANCE_CELLS * Field.GridSizeM)
                {
                    return false;
                }
            }

            List<RunSequencer.SequencedRun> ContinuousRuns =
                new List<RunSequencer.SequencedRun>(Oriented);
            List<TransitPlanner.Result> Connectors =
                new List<TransitPlanner.Result>();
            Double ConnectorDistanceM = 0.0;
            for (Int32 Index = 1; Index < ContinuousRuns.Count; Index += 1)
            {
                RunSequencer.SequencedRun Previous = ContinuousRuns[Index - 1];
                RunSequencer.SequencedRun Next = ContinuousRuns[Index];
                Double DirectM = Distance(Previous.Run.EndXy, Next.Run.StartXy);
                if ((DirectM > CORRIDOR_GAP_TOLERANCE_CELLS * Field.GridSizeM)
                    || (DirectM <= Constants.NUMERIC_COMPARISON_TOLERANCE))
                {
                    return false;
                }
                Double BridgeHeadingDeg = BearingDeg(
                    Previous.Run.EndXy, Next.Run.StartXy);
                Boolean DirectBridge = (HeadingDifferenceDeg(
                        Previous.Run.HeadingDeg, BridgeHeadingDeg)
                            <= CORRIDOR_BRIDGE_HEADING_TOLERANCE_DEG)
                    && (HeadingDifferenceDeg(
                        BridgeHeadingDeg, Next.Run.HeadingDeg)
                            <= CORRIDOR_BRIDGE_HEADING_TOLERANCE_DEG);
                TransitPlanner.Result? Connector;
                if (DirectBridge)
                {
                    Connector = BuildDirectCorridorBridge(
                        Previous.Run.EndXy,
                        Next.Run.StartXy,
                        SampleSpacingM,
                        Field);
                }
                else if (TryBuildWorkLaneShift(
                    Previous,
                    Next,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    out RunSequencer.SequencedRun AdjustedPrevious,
                    out TransitPlanner.Result WorkConnector))
                {
                    ContinuousRuns[Index - 1] = AdjustedPrevious;
                    Connector = WorkConnector;
                }
                else
                {
                    return false;
                }
                if (Connector == null) return false;
                Connectors.Add(Connector);
                ConnectorDistanceM += Connector.LengthM;
            }

            List<RunSequencer.SequencedRun> Runs =
                new List<RunSequencer.SequencedRun>();
            for (Int32 Index = 0; Index < ContinuousRuns.Count; Index += 1)
            {
                RunSequencer.SequencedRun Source = ContinuousRuns[Index];
                Double EntryKeep = Source.EntryLineupM;
                ConnectorPlanner.Pose Entry = Source.EntryPose;
                Double ExitKeep = Source.ExitLineupM;
                ConnectorPlanner.Pose Exit = Source.ExitPose;
                // A work-lane shift already starts on the shortened work end.
                // A lineup here pulls the pose off that curve and the shift is lost.
                Boolean WorkEntry = (Index > 0)
                    && Connectors[Index - 1].Mode.Contains(
                        "WORK_CORRIDOR",
                        StringComparison.Ordinal);
                Boolean WorkExit = (Index < (ContinuousRuns.Count - 1))
                    && Connectors[Index].Mode.Contains(
                        "WORK_CORRIDOR",
                        StringComparison.Ordinal);
                if ((Index > 0) && !WorkEntry)
                {
                    // Each dump piece keeps a straight into the work. The gap is shared with the piece behind it.
                    EntryKeep = LineupThatFits(Source.EntryLineupM, Connectors[Index - 1].LengthM);
                    Entry = PoseAlongRun(Source.Run, false, EntryKeep);
                }

                if ((Index < (ContinuousRuns.Count - 1)) && !WorkExit)
                {
                    ExitKeep = LineupThatFits(Source.ExitLineupM, Connectors[Index].LengthM);
                    Exit = PoseAlongRun(Source.Run, true, ExitKeep);
                }

                Runs.Add(new RunSequencer.SequencedRun(
                    Source.Run,
                    Entry,
                    Exit,
                    EntryKeep,
                    ExitKeep,
                    Source.StartCoverageShortfallM,
                    Source.EndCoverageShortfallM));
            }

            for (Int32 Index = 0; Index < Connectors.Count; Index += 1)
            {
                // The lane shift is already the tangent join. A later chord would replace it.
                if (Connectors[Index].Mode.Contains(
                    "WORK_CORRIDOR",
                    StringComparison.Ordinal))
                {
                    continue;
                }

                ConnectorPlanner.Pose From = Runs[Index].ExitPose;
                ConnectorPlanner.Pose To = Runs[Index + 1].EntryPose;
                TransitPlanner.Result? Bridge = TangentCorridorBridge(
                    From,
                    To,
                    SampleSpacingM,
                    Field);
                if (Bridge != null)
                {
                    Connectors[Index] = Bridge;
                    continue;
                }

                if (ConnectorMeets(Connectors[Index], From, To))
                {
                    continue;
                }

                TransitPlanner.Result Strict = TransitPlanner.Connect(
                    From,
                    To,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    EdgeAllowanceM: Field.GridSizeM);
                if (Strict.Success)
                {
                    Connectors[Index] = Strict;
                }
            }

            ConnectorDistanceM = 0.0;
            foreach (TransitPlanner.Result Connector in Connectors)
            {
                ConnectorDistanceM += Connector.LengthM;
            }

            Double InboundM = 0.0;
            Double LoadedFillOverlapM = 0.0;
            if (Inbound.HasValue)
            {
                TransitPlanner.Result Incoming =
                    TransitPlanner.Connect(
                        Inbound.Value,
                        Runs[0].EntryPose,
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field,
                        EdgeAllowanceM: Field.GridSizeM,
                        AllowForwardDetour: true);
                if (!Incoming.Success) return false;
                InboundM = Incoming.LengthM
                    + (Incoming.OperatorAlignmentRequired
                        ? MANUAL_CONNECTOR_PENALTY_M
                        : 0.0);
                LoadedFillOverlapM = AlignedLoadedOverlapM(
                    Incoming.Points, Runs, Field.GridSizeM);
            }
            RunSequencer.SequencedRun LastRun = Runs[Runs.Count - 1];
            // The bulb starts at the end of the exit lineup, facing back along it.
            ConnectorPlanner.Pose GradeEntry =
                new ConnectorPlanner.Pose(
                    LastRun.ExitPose.X,
                    LastRun.ExitPose.Y,
                    LastRun.ExitPose.HeadingDeg + Constants.DEGREES_PER_HALF_TURN);
            TransitPlanner.Result GradeTurn =
                TransitPlanner.Connect(
                    LastRun.ExitPose,
                    GradeEntry,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    EdgeAllowanceM: Field.GridSizeM,
                    AllowForwardDetour: true);
            if (!GradeTurn.Success)
            {
                // A long exit can leave no room for the bulb. Shorten it, and keep a straight when one still fits.
                Double[] Shorter = new Double[]
                {
                    Math.Max(Field.GridSizeM, SampleSpacingM),
                    0.0,
                };
                Boolean Fitted = false;
                foreach (Double ExitKeep in Shorter)
                {
                    ConnectorPlanner.Pose ShorterExit = PoseAlongRun(LastRun.Run, true, ExitKeep);
                    GradeEntry = new ConnectorPlanner.Pose(
                        ShorterExit.X,
                        ShorterExit.Y,
                        ShorterExit.HeadingDeg + Constants.DEGREES_PER_HALF_TURN);
                    GradeTurn = TransitPlanner.Connect(
                        ShorterExit,
                        GradeEntry,
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field,
                        EdgeAllowanceM: Field.GridSizeM,
                        AllowForwardDetour: true);
                    if (!GradeTurn.Success)
                    {
                        continue;
                    }

                    Runs[Runs.Count - 1] = new RunSequencer.SequencedRun(
                        LastRun.Run,
                        LastRun.EntryPose,
                        ShorterExit,
                        LastRun.EntryLineupM,
                        ExitKeep,
                        LastRun.StartCoverageShortfallM,
                        LastRun.EndCoverageShortfallM);
                    Fitted = true;
                    break;
                }

                if (!Fitted)
                {
                    return false;
                }
            }
            Double GradeTurnM = GradeTurn.LengthM
                + (GradeTurn.OperatorAlignmentRequired
                    ? MANUAL_CONNECTOR_PENALTY_M
                    : 0.0);
            Double LoadedOverlapPenaltyM = LoadedFillOverlapM
                >= Constants.HALF_SCALE * Field.GridSizeM
                    ? LOADED_FILL_OVERLAP_PENALTY_M + LoadedFillOverlapM
                    : 0.0;
            ScoreM = InboundM
                + (2.0 * ConnectorDistanceM)
                + GradeTurnM
                + LoadedOverlapPenaltyM;
            Candidate = new RunSequencer.Result(
                true,
                Runs,
                Connectors,
                ConnectorDistanceM,
                0.0,
                String.Empty);
            return true;
        }

        /// <summary>
        /// Returns a straight corridor only when that chord meets both lineup headings.
        /// A wider chord is a heading jump, so the caller keeps the lane shift.
        /// </summary>
        /// <param name="From">Pose the bridge has to leave.</param>
        /// <param name="To">Pose the bridge has to arrive on.</param>
        /// <param name="SampleSpacingM">Sample spacing in metres.</param>
        /// <param name="Field">Field the chord must stay inside.</param>
        /// <returns>The straight bridge, or null when the chord is not tangent.</returns>
        private static TransitPlanner.Result? TangentCorridorBridge
            (
            ConnectorPlanner.Pose From,
            ConnectorPlanner.Pose To,
            Double SampleSpacingM,
            Grid Field
            )
        {
            if (Distance((From.X, From.Y), (To.X, To.Y)) <= 0.05)
            {
                return null;
            }

            TransitPlanner.Result? Bridge = BuildDirectCorridorBridge(
                (From.X, From.Y),
                (To.X, To.Y),
                SampleSpacingM,
                Field);
            if (Bridge == null)
            {
                return null;
            }

            Double JoinLimitDeg =
                DrivabilityCheck.HEADING_JUMP_RAD
                * Constants.DEGREES_PER_HALF_TURN
                / Math.PI;
            Double ChordHeadingDeg = BearingDeg((From.X, From.Y), (To.X, To.Y));
            if ((HeadingDifferenceDeg(From.HeadingDeg, ChordHeadingDeg) > JoinLimitDeg)
                || (HeadingDifferenceDeg(ChordHeadingDeg, To.HeadingDeg) > JoinLimitDeg))
            {
                return null;
            }

            return Bridge;
        }

        /// <summary>
        /// Reports whether a connector already starts and ends on the two poses.
        /// </summary>
        /// <param name="Connector">Bridge already planned for this gap.</param>
        /// <param name="From">Pose the bridge has to leave.</param>
        /// <param name="To">Pose the bridge has to arrive on.</param>
        /// <returns>True when both ends sit on the poses.</returns>
        private static Boolean ConnectorMeets
            (
            TransitPlanner.Result Connector,
            ConnectorPlanner.Pose From,
            ConnectorPlanner.Pose To
            )
        {
            if ((Connector.Points == null) || (Connector.Points.Count < 2))
            {
                return false;
            }

            return (Distance(Connector.Points[0], (From.X, From.Y)) <= 0.05)
                && (Distance(Connector.Points[Connector.Points.Count - 1], (To.X, To.Y)) <= 0.05);
        }

        /// <summary>
        /// Builds a short direct bridge between compatible work fragments. This is
        /// deliberately not sent through the general turn planner: endpoint heading
        /// differences were already limited above and represent a slight correction,
        /// not a request for a full-radius loop.
        /// </summary>
        private static TransitPlanner.Result? BuildDirectCorridorBridge
            (
            (Double X, Double Y) Start,
            (Double X, Double Y) End,
            Double SampleSpacingM,
            Grid Field
            )
        {
            List<(Double X, Double Y)> Points = SampleStraight(
                Start, End, SampleSpacingM);
            FieldEdgePolicy Policy =
                new FieldEdgePolicy(Field, Field.GridSizeM);
            if (!Points.TrueForAll(Point =>
                Policy.ContainsWithExteriorAllowance(Point.X, Point.Y)))
            {
                return null;
            }
            Boolean LeavesField = Points.Exists(Point =>
                !Field.ContainsWorldXy(Point.X, Point.Y));
            Double LengthM = Distance(Start, End);
            String Mode = LeavesField
                ? "MANUAL_EDGE_CORRIDOR_BRIDGE"
                : "AUTO_CORRIDOR_BRIDGE";
            return new TransitPlanner.Result(
                true,
                LeavesField,
                Points,
                LengthM,
                new List<TransitPlanner.Leg>
                {
                    new TransitPlanner.Leg(LeavesField, Points),
                },
                LeavesField ? LengthM : 0.0,
                Mode,
                String.Empty,
                LeavesField);
        }

        /// <summary>
        /// Borrows the end of a long work run to make a forward, curvature-valid
        /// blade-down lane shift into a nearby parallel fragment. The same sampled
        /// bridge is later retraced during grading, avoiding a pair of full loops.
        /// </summary>
        private static Boolean TryBuildWorkLaneShift
            (
            RunSequencer.SequencedRun Previous,
            RunSequencer.SequencedRun Next,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            out RunSequencer.SequencedRun AdjustedPrevious,
            out TransitPlanner.Result Connector
            )
        {
            AdjustedPrevious = Previous;
            Connector = new TransitPlanner.Result(
                false,
                false,
                new List<(Double X, Double Y)>(),
                0.0,
                new List<TransitPlanner.Leg>(),
                0.0,
                "FAILED",
                "No bounded work lane shift exists.");
            if (HeadingDifferenceDeg(
                Previous.Run.HeadingDeg,
                Next.Run.HeadingDeg) > CORRIDOR_HEADING_TOLERANCE_DEG)
            {
                return false;
            }

            Double HeadingRad = Previous.Run.HeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
            Double UnitX = Math.Sin(HeadingRad);
            Double UnitY = Math.Cos(HeadingRad);
            Double Dx = Next.Run.StartXy.X - Previous.Run.EndXy.X;
            Double Dy = Next.Run.StartXy.Y - Previous.Run.EndXy.Y;
            Double ForwardM = (Dx * UnitX) + (Dy * UnitY);
            Double LateralM = Math.Abs((-Dx * UnitY) + (Dy * UnitX));
            if ((ForwardM < -Constants.QUARTER_SCALE * Field.GridSizeM)
                || (LateralM <= CORRIDOR_LATERAL_TOLERANCE_CELLS * Field.GridSizeM)
                || (LateralM > WORK_LANE_SHIFT_LATERAL_TOLERANCE_CELLS
                    * Field.GridSizeM))
            {
                return false;
            }

            Double MinimumRemainingWorkM = Constants.HALF_SCALE * Field.GridSizeM;
            Double MaximumBorrowM = Math.Min(
                4.0 * MinimumRadiusM,
                Previous.Run.LengthM - MinimumRemainingWorkM);
            if (MaximumBorrowM <= SampleSpacingM) return false;
            Double BorrowStepM = Math.Max(
                SampleSpacingM,
                0.125 * Field.GridSizeM);
            for (Double BorrowM = BorrowStepM;
                BorrowM <= MaximumBorrowM + Constants.NUMERIC_COMPARISON_TOLERANCE;
                BorrowM += BorrowStepM)
            {
                Double CandidateBorrowM = Math.Min(BorrowM, MaximumBorrowM);
                (Double X, Double Y) ShiftStart = (
                    Previous.Run.EndXy.X - (UnitX * CandidateBorrowM),
                    Previous.Run.EndXy.Y - (UnitY * CandidateBorrowM));
                TransitPlanner.Result Candidate =
                    TransitPlanner.Connect(
                        new ConnectorPlanner.Pose(
                            ShiftStart.X,
                            ShiftStart.Y,
                            Previous.Run.HeadingDeg),
                        new ConnectorPlanner.Pose(
                            Next.Run.StartXy.X,
                            Next.Run.StartXy.Y,
                            Next.Run.HeadingDeg),
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field,
                        AllowManualAssist: false,
                        EdgeAllowanceM: Field.GridSizeM);
                Double DirectCandidateM = Distance(
                    ShiftStart,
                    Next.Run.StartXy);
                if (!Candidate.Success
                    || (Candidate.LengthM > 1.5 * DirectCandidateM + Constants.NUMERIC_COMPARISON_TOLERANCE))
                {
                    if (CandidateBorrowM >= MaximumBorrowM - Constants.NUMERIC_COMPARISON_TOLERANCE) break;
                    continue;
                }

                CoveragePlanner.Run AdjustedRun =
                    new CoveragePlanner.Run(
                        Previous.Run.Cells,
                        Previous.Run.StartXy,
                        ShiftStart,
                        Previous.Run.HeadingDeg,
                        Previous.Run.MaximumLateralErrorM,
                        Previous.Run.DrivePoints);
                AdjustedPrevious = new RunSequencer.SequencedRun(
                    AdjustedRun,
                    Previous.EntryPose,
                    WorkEndPose(AdjustedRun),
                    Previous.EntryLineupM,
                    0.0,
                    Previous.StartCoverageShortfallM,
                    Previous.EndCoverageShortfallM);
                Connector = new TransitPlanner.Result(
                    true,
                    false,
                    Candidate.Points,
                    Candidate.LengthM,
                    Candidate.Legs,
                    0.0,
                    "AUTO_WORK_CORRIDOR_BRIDGE",
                    String.Empty);
                return true;
            }
            return false;
        }

        /// <summary>Samples one direct bridge densely enough for boundary validation.</summary>
        private static List<(Double X, Double Y)> SampleStraight
            (
            (Double X, Double Y) Start,
            (Double X, Double Y) End,
            Double SampleSpacingM
            )
        {
            Double LengthM = Distance(Start, End);
            Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(LengthM / SampleSpacingM));
            List<(Double X, Double Y)> Points =
                new List<(Double X, Double Y)>(Steps + 1);
            for (Int32 Index = 0; Index <= Steps; Index += 1)
            {
                Double T = (Double)Index / Steps;
                Points.Add((
                    Start.X + ((End.X - Start.X) * T),
                    Start.Y + ((End.Y - Start.Y) * T)));
            }
            return Points;
        }

        /// <summary>Reverses one sequenced run while retaining its available lineups.</summary>
        private static RunSequencer.SequencedRun ReverseSequencedRun
            (
            RunSequencer.SequencedRun Source
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Source.Run.Cells);
            Cells.Reverse();
            CoveragePlanner.Run Reversed = new CoveragePlanner.Run(
                Cells,
                Source.Run.EndXy,
                Source.Run.StartXy,
                (Source.Run.HeadingDeg + Constants.DEGREES_PER_HALF_TURN) % Constants.DEGREES_PER_TURN,
                Source.Run.MaximumLateralErrorM,
                Source.Run.ReversedDrivePoints());
            return new RunSequencer.SequencedRun(
                Reversed,
                ReversePose(Source.ExitPose),
                ReversePose(Source.EntryPose),
                Source.ExitLineupM,
                Source.EntryLineupM,
                Source.EndCoverageShortfallM,
                Source.StartCoverageShortfallM);
        }

        /// <summary>Creates a work-start pose with no preceding lineup.</summary>
        private static ConnectorPlanner.Pose WorkStartPose
            (
            CoveragePlanner.Run Run
            ) => new ConnectorPlanner.Pose(
                Run.StartXy.X, Run.StartXy.Y, Run.HeadingDeg);

        /// <summary>Creates a work-end pose with no following exit lineup.</summary>
        private static ConnectorPlanner.Pose WorkEndPose
            (
            CoveragePlanner.Run Run
            ) => new ConnectorPlanner.Pose(
                Run.EndXy.X, Run.EndXy.Y, Run.HeadingDeg);

        /// <summary>Reverses a pose heading without moving its position.</summary>
        private static ConnectorPlanner.Pose ReversePose
            (
            ConnectorPlanner.Pose Pose
            ) => new ConnectorPlanner.Pose(
                Pose.X, Pose.Y, (Pose.HeadingDeg + Constants.DEGREES_PER_HALF_TURN) % Constants.DEGREES_PER_TURN);

        /// <summary>Projects one point onto a unit direction.</summary>
        private static Double Projection
            (
            (Double X, Double Y) Point,
            Double UnitX,
            Double UnitY
            ) => (Point.X * UnitX) + (Point.Y * UnitY);

        /// <summary>Returns Euclidean point distance.</summary>
        private static Double Distance
            (
            (Double X, Double Y) A,
            (Double X, Double Y) B
            )
        {
            Double Dx = B.X - A.X;
            Double Dy = B.Y - A.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>Returns the navigation bearing used by work-run headings.</summary>
        private static Double BearingDeg
            (
            (Double X, Double Y) A,
            (Double X, Double Y) B
            )
        {
            Double Bearing = Math.Atan2(B.X - A.X, B.Y - A.Y) * Constants.DEGREES_PER_HALF_TURN / Math.PI;
            return (Bearing + Constants.DEGREES_PER_TURN) % Constants.DEGREES_PER_TURN;
        }

        /// <summary>Returns the unsigned shortest heading difference.</summary>
        private static Double HeadingDifferenceDeg
            (
            Double A,
            Double B
            )
        {
            Double Delta = Math.Abs(((A - B + Constants.ANGLE_NORMALIZATION_OFFSET_DEGREES) % Constants.DEGREES_PER_TURN) - Constants.DEGREES_PER_HALF_TURN);
            return Delta;
        }

        /// <summary>
        /// Measures loaded inbound travel that already follows an assigned fill corridor.
        /// Such travel should normally become fill work instead of blade-up deadheading.
        /// </summary>
        private static Double AlignedLoadedOverlapM
            (
            List<(Double X, Double Y)> IncomingPoints,
            List<RunSequencer.SequencedRun> FillRuns,
            Double CorridorWidthM
            )
        {
            Double OverlapM = 0.0;
            Double MaximumLateralDistanceM = CorridorWidthM;
            for (Int32 Index = 1; Index < IncomingPoints.Count; Index += 1)
            {
                (Double X, Double Y) Start = IncomingPoints[Index - 1];
                (Double X, Double Y) End = IncomingPoints[Index];
                Double SegmentLengthM = Distance(Start, End);
                if (SegmentLengthM <= Constants.NUMERIC_COMPARISON_TOLERANCE) continue;

                Double SegmentHeadingDeg = BearingDeg(Start, End);
                (Double X, Double Y) Midpoint = (
                    Constants.HALF_SCALE * (Start.X + End.X),
                    Constants.HALF_SCALE * (Start.Y + End.Y));
                foreach (RunSequencer.SequencedRun FillRun in FillRuns)
                {
                    Double AlignmentDeg = HeadingDifferenceDeg(
                        SegmentHeadingDeg, FillRun.Run.HeadingDeg);
                    AlignmentDeg = Math.Min(AlignmentDeg, Constants.DEGREES_PER_HALF_TURN - AlignmentDeg);
                    if (AlignmentDeg > LOADED_FILL_ALIGNMENT_TOLERANCE_DEG)
                    {
                        continue;
                    }
                    if (PointToSegmentDistanceM(
                            Midpoint,
                            FillRun.Run.StartXy,
                            FillRun.Run.EndXy)
                        <= MaximumLateralDistanceM)
                    {
                        OverlapM += SegmentLengthM;
                        break;
                    }
                }
            }
            return OverlapM;
        }

        /// <summary>Returns the shortest distance from a point to a finite line segment.</summary>
        private static Double PointToSegmentDistanceM
            (
            (Double X, Double Y) Point,
            (Double X, Double Y) Start,
            (Double X, Double Y) End
            )
        {
            Double Dx = End.X - Start.X;
            Double Dy = End.Y - Start.Y;
            Double LengthSquaredM = (Dx * Dx) + (Dy * Dy);
            if (LengthSquaredM <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE) return Distance(Point, Start);
            Double Fraction = ((Point.X - Start.X) * Dx
                + (Point.Y - Start.Y) * Dy) / LengthSquaredM;
            Fraction = Math.Max(0.0, Math.Min(1.0, Fraction));
            return Distance(Point, (
                Start.X + (Fraction * Dx),
                Start.Y + (Fraction * Dy)));
        }

        /// <summary>Appends grade runs with newly computed connectors.</summary>
        private static Boolean AppendPreparedRuns
            (
            List<Segment> Output,
            List<RunSequencer.SequencedRun> Runs,
            Phase LineupPhase,
            Phase WorkPhase,
            Phase ExitPhase,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            ref Int32 ManualAssistCount,
            out String FailureReason
            )
        {
            FailureReason = String.Empty;
            for (Int32 Index = 0; Index < Runs.Count; Index += 1)
            {
                if ((Index > 0) && !AppendTransit(
                    Output, ref ManualAssistCount, Runs[Index - 1].ExitPose,
                    Runs[Index].EntryPose, Phase.Transit, MinimumRadiusM, SampleSpacingM, Field,
                    out FailureReason))
                {
                    return false;
                }
                AppendPreparedRun(Output, Runs[Index], LineupPhase, WorkPhase, ExitPhase);
            }
            return true;
        }

        /// <summary>Returns true when every internal fill transition is a direct corridor bridge.</summary>
        private static Boolean UsesCorridorBridges
            (
            RunSequencer.Result Sequence
            )
        {
            if ((Sequence.Runs.Count <= 1)
                || (Sequence.Connectors.Count != Sequence.Runs.Count - 1))
            {
                return false;
            }
            foreach (TransitPlanner.Result Connector in Sequence.Connectors)
            {
                if (!Connector.Mode.EndsWith(
                    "CORRIDOR_BRIDGE", StringComparison.Ordinal)) return false;
            }
            return true;
        }

        /// <summary>
        /// Returns true when grading can safely retrace every accepted fill connector.
        /// Reversing a sampled forward-only automatic curve preserves its radius while
        /// avoiding a second, unrelated connector plan between the same work runs.
        /// </summary>
        private static Boolean CanRetraceFillConnectors
            (
            RunSequencer.Result Sequence
            )
        {
            if ((Sequence.Runs.Count <= 1)
                || (Sequence.Connectors.Count != Sequence.Runs.Count - 1))
            {
                return false;
            }
            foreach (TransitPlanner.Result Connector in Sequence.Connectors)
            {
                if (!Connector.Success || Connector.OperatorAlignmentRequired) return false;
            }
            return true;
        }

        /// <summary>
        /// Appends reverse-order grading while retracing each accepted fill bridge.
        /// This preserves one continuous grade phase without replanning short gaps as turns.
        /// </summary>
        private static Boolean AppendPreparedRunsWithReversedConnectors
            (
            List<Segment> Output,
            List<RunSequencer.SequencedRun> Runs,
            List<TransitPlanner.Result> FillConnectors,
            Phase LineupPhase,
            Phase WorkPhase,
            Phase ExitPhase,
            ref Int32 ManualAssistCount
            )
        {
            if (FillConnectors.Count != Runs.Count - 1) return false;
            for (Int32 Index = 0; Index < Runs.Count; Index += 1)
            {
                if (Index > 0)
                {
                    TransitPlanner.Result Connector = ReverseTransit(
                        FillConnectors[FillConnectors.Count - Index]);
                    AppendSequenceConnector(
                        Output,
                        ref ManualAssistCount,
                        Connector,
                        Phase.Transit,
                        WorkPhase,
                        Runs[Index - 1].EndCoverageShortfallM,
                        Runs[Index].StartCoverageShortfallM);
                }
                AppendPreparedRun(Output, Runs[Index], LineupPhase, WorkPhase, ExitPhase);
            }
            return true;
        }

        /// <summary>Reverses one fully sampled transit and all of its action legs.</summary>
        private static TransitPlanner.Result ReverseTransit
            (
            TransitPlanner.Result Source
            )
        {
            List<(Double X, Double Y)> Points =
                new List<(Double X, Double Y)>(Source.Points);
            Points.Reverse();
            List<TransitPlanner.Leg> Legs =
                new List<TransitPlanner.Leg>();
            for (Int32 Index = Source.Legs.Count - 1; Index >= 0; Index -= 1)
            {
                TransitPlanner.Leg SourceLeg = Source.Legs[Index];
                List<(Double X, Double Y)> LegPoints =
                    new List<(Double X, Double Y)>(SourceLeg.Points);
                LegPoints.Reverse();
                Legs.Add(new TransitPlanner.Leg(
                    SourceLeg.OperatorAlignmentRequired, LegPoints));
            }
            return new TransitPlanner.Result(
                Source.Success,
                Source.OperatorAlignmentRequired,
                Points,
                Source.LengthM,
                Legs,
                Source.ManualAssistDistanceM,
                "REVERSE_" + Source.Mode,
                Source.FailureReason,
                Source.LeavesField);
        }

        /// <summary>Appends entry lineup, blade-down work, and exit lineup.</summary>
        private static void AppendPreparedRun
            (
            List<Segment> Output,
            RunSequencer.SequencedRun Run,
            Phase LineupPhase,
            Phase WorkPhase,
            Phase ExitPhase
            )
        {
            Output.Add(new Segment(LineupPhase, false, new List<(Double X, Double Y)>
            {
                (Run.EntryPose.X, Run.EntryPose.Y),
                Run.Run.StartXy,
            }));
            List<(Double X, Double Y)> Work = Run.Run.DrivePoints != null
                && (Run.Run.DrivePoints.Count >= 2)
                ? new List<(Double X, Double Y)>(Run.Run.DrivePoints)
                : new List<(Double X, Double Y)>
                {
                    Run.Run.StartXy,
                    Run.Run.EndXy,
                };
            Output.Add(new Segment(WorkPhase, true, Work));
            Output.Add(new Segment(ExitPhase, false, new List<(Double X, Double Y)>
            {
                Run.Run.EndXy,
                (Run.ExitPose.X, Run.ExitPose.Y),
            }));
        }

        /// <summary>Builds reverse-drive-order grade runs over completed fill work.</summary>
        static public List<RunSequencer.SequencedRun> BuildGradeRuns
            (
            List<RunSequencer.SequencedRun> FillRuns,
            Double PreferredLineupM,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            List<RunSequencer.SequencedRun> Output =
                new List<RunSequencer.SequencedRun>();
            for (Int32 Index = FillRuns.Count - 1; Index >= 0; Index -= 1)
            {
                Output.Add(ReverseSequencedRun(FillRuns[Index]));
            }
            return Output;
        }

        /// <summary>
        /// Reverses the complete drive order of a prepared work sequence.  Every
        /// work run, sampled connector, lineup, and coverage-shortfall endpoint
        /// is reversed without changing the assigned cells or depths.
        /// </summary>
        static internal RunSequencer.Result ReversePreparedSequence
            (
            RunSequencer.Result Sequence
            )
        {
            if (Sequence == null) throw new ArgumentNullException(nameof(Sequence));
            List<RunSequencer.SequencedRun> Runs = Sequence.Runs
                .AsEnumerable()
                .Reverse()
                .Select(ReverseSequencedRun)
                .ToList();
            List<TransitPlanner.Result> Connectors = Sequence.Connectors
                .AsEnumerable()
                .Reverse()
                .Select(ReverseTransit)
                .ToList();
            return new RunSequencer.Result(
                Sequence.Success,
                Runs,
                Connectors,
                Sequence.ConnectorDistanceM,
                Sequence.MinimumLineupM,
                Sequence.FailureReason,
                Sequence.InfeasibleRunIndices);
        }

        /// <summary>
        /// Checks the forward-only turnaround and reverse-order connectors needed to
        /// grade an already prepared fill sequence.  Unlike <see cref="Build"/>, this
        /// does not rebuild the fill sequence or allocate lifecycle segments merely
        /// to answer a feasibility question.
        /// </summary>
        static public Boolean SupportsPreparedGradeReturn
            (
            RunSequencer.Result FillSequence,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            out String FailureReason,
            Boolean RetainResults = false
            )
        {
            FailureReason = String.Empty;
            if (!FillSequence.Success)
            {
                FailureReason = FillSequence.FailureReason;
                return false;
            }
            if (FillSequence.Runs.Count == 0) return true;

            List<RunSequencer.SequencedRun> GradeRuns = BuildGradeRuns(
                FillSequence.Runs,
                0.0,
                MinimumRadiusM,
                SampleSpacingM,
                Field);
            TransitPlanner.Result TurnToGrade =
                TransitPlanner.Connect(
                    FillSequence.Runs[FillSequence.Runs.Count - 1].ExitPose,
                    GradeRuns[0].EntryPose,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    EdgeAllowanceM: Field.GridSizeM,
                    AllowForwardDetour: true,
                    RetainResult: RetainResults);
            if (!TurnToGrade.Success)
            {
                FailureReason = TurnToGrade.FailureReason;
                return false;
            }

            if (CanRetraceFillConnectors(FillSequence)) return true;
            for (Int32 Index = 1; Index < GradeRuns.Count; Index += 1)
            {
                TransitPlanner.Result Connector =
                    TransitPlanner.Connect(
                        GradeRuns[Index - 1].ExitPose,
                        GradeRuns[Index].EntryPose,
                        MinimumRadiusM,
                        SampleSpacingM,
                        Field,
                        EdgeAllowanceM: Field.GridSizeM,
                        AllowForwardDetour: true,
                        RetainResult: RetainResults);
                if (Connector.Success) continue;
                FailureReason = Connector.FailureReason;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Aims the connector at the heading the next run is actually drawn on.
        /// A lineup uses the chord into the work; otherwise the work's first step.
        /// </summary>
        /// <param name="Run">The run the connector is about to enter.</param>
        /// <returns>Entry position with the drawn heading.</returns>
        private static ConnectorPlanner.Pose HeadingIntoRun(RunSequencer.SequencedRun Run)
        {
            ConnectorPlanner.Pose Pose = Run.EntryPose;
            if (Run.EntryLineupM > 0.05)
            {
                Double LineDx = Run.Run.StartXy.X - Pose.X;
                Double LineDy = Run.Run.StartXy.Y - Pose.Y;
                if (((LineDx * LineDx) + (LineDy * LineDy)) > 1e-4)
                {
                    return new ConnectorPlanner.Pose(Pose.X, Pose.Y, CompassOf(LineDx, LineDy));
                }
            }

            IReadOnlyList<(Double X, Double Y)> Points = Run.Run.DrivePoints;
            if ((Points == null) || (Points.Count < 2))
            {
                return new ConnectorPlanner.Pose(
                    Pose.X,
                    Pose.Y,
                    CompassOf(
                        Run.Run.EndXy.X - Run.Run.StartXy.X,
                        Run.Run.EndXy.Y - Run.Run.StartXy.Y));
            }

            const Double LookM = 0.5;
            Double Forward = 0.0;
            Int32 End = 0;
            while ((End < Points.Count - 1) && (Forward < LookM))
            {
                Double StepX = Points[End + 1].X - Points[End].X;
                Double StepY = Points[End + 1].Y - Points[End].Y;
                Forward += Math.Sqrt((StepX * StepX) + (StepY * StepY));
                End += 1;
            }

            return new ConnectorPlanner.Pose(
                Pose.X,
                Pose.Y,
                CompassOf(Points[End].X - Points[0].X, Points[End].Y - Points[0].Y));
        }

        /// <summary>Compass heading of a step, 0 north, clockwise.</summary>
        /// <param name="Dx">East component.</param>
        /// <param name="Dy">North component.</param>
        /// <returns>Degrees in 0..360.</returns>
        private static Double CompassOf(Double Dx, Double Dy)
        {
            if (((Dx * Dx) + (Dy * Dy)) <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
            {
                return 0.0;
            }

            Double Compass = (Math.Atan2(Dx, Dy) * Constants.DEGREES_PER_HALF_TURN / Math.PI)
                + Constants.DEGREES_PER_TURN;
            return Compass % Constants.DEGREES_PER_TURN;
        }

        /// <summary>
        /// Keeps the connector's start position and takes its heading from the
        /// path that already arrived there. A short stub is ignored.
        /// </summary>
        /// <param name="Pose">Pose the planner stored for this end.</param>
        /// <param name="Segments">Segments already appended, in drive order.</param>
        /// <returns>The pose the connector should leave on.</returns>
        private static ConnectorPlanner.Pose HeadingAlongArrival
            (
            ConnectorPlanner.Pose Pose,
            List<Segment> Segments
            )
        {
            const Double LookM = 0.5;
            for (Int32 Index = Segments.Count - 1; Index >= 0; Index -= 1)
            {
                List<(Double X, Double Y)> Points = Segments[Index].Points;
                if ((Points == null) || (Points.Count < 2))
                {
                    continue;
                }

                Double Length = 0.0;
                for (Int32 Point = 1; Point < Points.Count; Point += 1)
                {
                    Double Sx = Points[Point].X - Points[Point - 1].X;
                    Double Sy = Points[Point].Y - Points[Point - 1].Y;
                    Length += Math.Sqrt((Sx * Sx) + (Sy * Sy));
                }

                if (Length < 0.05)
                {
                    continue;
                }

                Double Back = 0.0;
                Int32 Start = Points.Count - 1;
                while ((Start > 0) && (Back < LookM))
                {
                    Double Sx = Points[Start].X - Points[Start - 1].X;
                    Double Sy = Points[Start].Y - Points[Start - 1].Y;
                    Back += Math.Sqrt((Sx * Sx) + (Sy * Sy));
                    Start -= 1;
                }

                Double Dx = Points[Points.Count - 1].X - Points[Start].X;
                Double Dy = Points[Points.Count - 1].Y - Points[Start].Y;
                if (((Dx * Dx) + (Dy * Dy)) <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
                {
                    continue;
                }

                Double Compass = (Math.Atan2(Dx, Dy) * Constants.DEGREES_PER_HALF_TURN / Math.PI)
                    + Constants.DEGREES_PER_TURN;
                Compass %= Constants.DEGREES_PER_TURN;
                return new ConnectorPlanner.Pose(Pose.X, Pose.Y, Compass);
            }

            return Pose;
        }

        /// <summary>Plans and appends one lifecycle transit.</summary>
        private static Boolean AppendTransit
            (
            List<Segment> Output,
            ref Int32 ManualAssistCount,
            ConnectorPlanner.Pose Start,
            ConnectorPlanner.Pose End,
            Phase TransitPhase,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field,
            out String FailureReason
            )
        {
            // The stored pose can face a different way than the path that just
            // arrived. The connector has to leave on the path's heading.
            Start = HeadingAlongArrival(Start, Output);
            TransitPlanner.Result Transit = TransitPlanner.Connect(
                Start,
                End,
                MinimumRadiusM,
                SampleSpacingM,
                Field,
                EdgeAllowanceM: Field.GridSizeM,
                AllowForwardDetour: true);
            FailureReason = Transit.FailureReason;
            if (!Transit.Success) return false;
            AppendTransitResult(Output, ref ManualAssistCount, Transit, TransitPhase);
            return true;
        }

        /// <summary>
        /// Joins a ribbon when the in-field turn does not fit.
        /// The retry may leave the field so it can arrive on the lineup heading.
        /// A straight chord is only the last resort, and it is what the heading check rejects.
        /// </summary>
        /// <param name="Output">Lifecycle segments.</param>
        /// <param name="ManualAssistCount">Operator alignments, updated when the retry needs one.</param>
        /// <param name="Start">Pose the machine already holds.</param>
        /// <param name="End">Pose the next lineup needs.</param>
        /// <param name="TransitPhase">Phase drawn for the join.</param>
        /// <param name="MinimumRadiusM">Turning-circle radius in metres.</param>
        /// <param name="SampleSpacingM">Connector sample spacing in metres.</param>
        /// <param name="Field">Field the first attempt had to stay in.</param>
        private static void AppendRibbonJoin
            (
            List<Segment> Output,
            ref Int32 ManualAssistCount,
            ConnectorPlanner.Pose Start,
            ConnectorPlanner.Pose End,
            Phase TransitPhase,
            Double MinimumRadiusM,
            Double SampleSpacingM,
            Grid Field
            )
        {
            using (GuidanceOptions.PushAllowLeaveField(true))
            {
                if (AppendTransit(
                    Output,
                    ref ManualAssistCount,
                    Start,
                    End,
                    TransitPhase,
                    MinimumRadiusM,
                    SampleSpacingM,
                    Field,
                    out String _))
                {
                    return;
                }
            }

            AppendDirectJoin(Output, Start, End, TransitPhase);
        }

        /// <summary>
        /// Joins two ribbon poses with a straight blade-up segment when the turning circle does not fit.
        /// </summary>
        /// <param name="Output">Lifecycle segments.</param>
        /// <param name="Start">Pose the machine already holds.</param>
        /// <param name="End">Pose the next lineup needs.</param>
        /// <param name="TransitPhase">Phase drawn for the join.</param>
        private static void AppendDirectJoin
            (
            List<Segment> Output,
            ConnectorPlanner.Pose Start,
            ConnectorPlanner.Pose End,
            Phase TransitPhase
            )
        {
            Output.Add(new Segment(
                TransitPhase,
                false,
                new List<(Double X, Double Y)>
                {
                    (Start.X, Start.Y),
                    (End.X, End.Y),
                }));
        }

        /// <summary>Appends a transit under its automatic or explicit manual-assist phase.</summary>
        private static void AppendTransitResult
            (
            List<Segment> Output,
            ref Int32 ManualAssistCount,
            TransitPlanner.Result Transit,
            Phase TransitPhase
            )
        {
            foreach (TransitPlanner.Leg Leg in Transit.Legs)
            {
                Phase SelectedPhase = Leg.OperatorAlignmentRequired
                    ? Phase.ManualAssist
                    : TransitPhase;
                if (Leg.OperatorAlignmentRequired) ManualAssistCount += 1;
                Output.Add(new Segment(SelectedPhase, false, Leg.Points));
            }
        }

        /// <summary>
        /// Appends a normal blade-up connector or a curvature-valid blade-down work
        /// bridge that was intentionally borrowed from adjacent fill endpoints.
        /// </summary>
        private static void AppendSequenceConnector
            (
            List<Segment> Output,
            ref Int32 ManualAssistCount,
            TransitPlanner.Result Connector,
            Phase TransitPhase,
            Phase WorkPhase,
            Double PreviousEndWorkM = 0.0,
            Double NextStartWorkM = 0.0
            )
        {
            if (Connector.Mode.Contains(
                "WORK_CORRIDOR_BRIDGE",
                StringComparison.Ordinal))
            {
                foreach (TransitPlanner.Leg Leg in Connector.Legs)
                {
                    if (Leg.OperatorAlignmentRequired)
                    {
                        ManualAssistCount += 1;
                        Output.Add(new Segment(Phase.ManualAssist, false, Leg.Points));
                    }
                    else
                    {
                        Output.Add(new Segment(WorkPhase, true, OpenWork(Leg.Points)));
                    }
                }
                return;
            }

            if (Connector.OperatorAlignmentRequired
                || ((PreviousEndWorkM <= Constants.NUMERIC_COMPARISON_TOLERANCE) && (NextStartWorkM <= Constants.NUMERIC_COMPARISON_TOLERANCE)))
            {
                AppendTransitResult(
                    Output, ref ManualAssistCount, Connector, TransitPhase);
                return;
            }

            Double LengthM = PolylineLength(Connector.Points);
            if (LengthM <= Constants.NUMERIC_COMPARISON_TOLERANCE)
            {
                AppendTransitResult(
                    Output, ref ManualAssistCount, Connector, TransitPhase);
                return;
            }
            Double RequestedWorkM = Math.Max(0.0, PreviousEndWorkM)
                + Math.Max(0.0, NextStartWorkM);
            Double Scale = RequestedWorkM > LengthM
                ? LengthM / RequestedWorkM
                : 1.0;
            Double PrefixWorkM = Math.Max(0.0, PreviousEndWorkM) * Scale;
            Double SuffixWorkM = Math.Max(0.0, NextStartWorkM) * Scale;
            Double TransitStartM = PrefixWorkM;
            Double TransitEndM = LengthM - SuffixWorkM;
            AppendPolylineSlice(Output, Connector.Points, 0.0, TransitStartM,
                WorkPhase, true, true);
            AppendPolylineSlice(Output, Connector.Points, TransitStartM, TransitEndM,
                TransitPhase, false);
            AppendPolylineSlice(Output, Connector.Points, TransitEndM, LengthM,
                WorkPhase, true, true);
        }

        /// <summary>Appends a non-empty arc-length slice of a sampled connector.</summary>
        private static void AppendPolylineSlice
            (
            List<Segment> Output,
            List<(Double X, Double Y)> Points,
            Double StartM,
            Double EndM,
            Phase SelectedPhase,
            Boolean BladeDown,
            Boolean OpenBlade = false
            )
        {
            List<(Double X, Double Y)> Slice = PolylineSlice(Points, StartM, EndM);
            if ((Slice.Count >= 2) && (PolylineLength(Slice) > Constants.NUMERIC_COMPARISON_TOLERANCE))
            {
                Output.Add(new Segment(
                    SelectedPhase,
                    BladeDown,
                    OpenBlade ? OpenWork(Slice) : Slice));
            }
        }

        /// <summary>
        /// Pulls a blade-down polyline open until the drivability sample accepts it.
        /// </summary>
        /// <param name="Points">Path in drive order.</param>
        /// <returns>The opened path. Fewer than three points are unchanged.</returns>
        private static List<(Double X, Double Y)> OpenWork
            (
            List<(Double X, Double Y)> Points
            )
        {
            if ((Points == null) || (Points.Count < 3))
            {
                return Points;
            }

            return DrivabilityCheck.OpenUntilDrivable(Points, SmallLoadRules.TurningRadiusM);
        }

        /// <summary>Returns an interpolated arc-length slice of a polyline.</summary>
        private static List<(Double X, Double Y)> PolylineSlice
            (
            List<(Double X, Double Y)> Points,
            Double StartM,
            Double EndM
            )
        {
            List<(Double X, Double Y)> Output = new List<(Double X, Double Y)>();
            if (Points.Count == 0) return Output;
            Double TotalM = PolylineLength(Points);
            Double ClampedStartM = Math.Max(0.0, Math.Min(StartM, TotalM));
            Double ClampedEndM = Math.Max(ClampedStartM, Math.Min(EndM, TotalM));
            Double TravelM = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                (Double X, Double Y) A = Points[Index - 1];
                (Double X, Double Y) B = Points[Index];
                Double Dx = B.X - A.X;
                Double Dy = B.Y - A.Y;
                Double SegmentM = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (SegmentM <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE) continue;
                Double SegmentStartM = TravelM;
                Double SegmentEndM = TravelM + SegmentM;
                if ((SegmentEndM + Constants.NUMERIC_COMPARISON_TOLERANCE >= ClampedStartM)
                    && (SegmentStartM - Constants.NUMERIC_COMPARISON_TOLERANCE <= ClampedEndM))
                {
                    Double LocalStartM = Math.Max(ClampedStartM, SegmentStartM);
                    Double LocalEndM = Math.Min(ClampedEndM, SegmentEndM);
                    if (LocalEndM + Constants.NUMERIC_COMPARISON_TOLERANCE >= LocalStartM)
                    {
                        (Double X, Double Y) SliceStart = InterpolatePoint(
                            A, B, (LocalStartM - SegmentStartM) / SegmentM);
                        (Double X, Double Y) SliceEnd = InterpolatePoint(
                            A, B, (LocalEndM - SegmentStartM) / SegmentM);
                        if ((Output.Count == 0)
                            || (Distance(Output[Output.Count - 1], SliceStart) > Constants.NUMERIC_COMPARISON_TOLERANCE))
                        {
                            Output.Add(SliceStart);
                        }
                        if ((Output.Count == 0)
                            || (Distance(Output[Output.Count - 1], SliceEnd) > Constants.NUMERIC_COMPARISON_TOLERANCE))
                        {
                            Output.Add(SliceEnd);
                        }
                    }
                }
                TravelM = SegmentEndM;
                if (TravelM > ClampedEndM + Constants.NUMERIC_COMPARISON_TOLERANCE) break;
            }
            return Output;
        }

        /// <summary>Returns the point at a clamped fraction along one segment.</summary>
        private static (Double X, Double Y) InterpolatePoint
            (
            (Double X, Double Y) Start,
            (Double X, Double Y) End,
            Double Fraction
            )
        {
            Double Clamped = Math.Max(0.0, Math.Min(1.0, Fraction));
            return (
                Start.X + ((End.X - Start.X) * Clamped),
                Start.Y + ((End.Y - Start.Y) * Clamped));
        }

        /// <summary>Computes sampled polyline length.</summary>
        private static Double PolylineLength
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double LengthM = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                LengthM += Distance(Points[Index - 1], Points[Index]);
            }
            return LengthM;
        }

        /// <summary>Computes total segment distance without counting shared endpoints twice.</summary>
        internal static Double TotalDistance
            (
            List<Segment> Segments
            )
        {
            Double TotalM = 0.0;
            foreach (Segment Segment in Segments)
            {
                for (Int32 Index = 1; Index < Segment.Points.Count; Index += 1)
                {
                    Double Dx = Segment.Points[Index].X - Segment.Points[Index - 1].X;
                    Double Dy = Segment.Points[Index].Y - Segment.Points[Index - 1].Y;
                    TotalM += Math.Sqrt((Dx * Dx) + (Dy * Dy));
                }
            }
            return TotalM;
        }

        /// <summary>Creates a failed partial lifecycle for diagnostics.</summary>
        private static Result Failure
            (
            List<Segment> Segments,
            Int32 ManualAssistCount,
            String Reason
            )
        {
            return new Result(false, Segments, ManualAssistCount,
                TotalDistance(Segments), Reason);
        }
    }
}

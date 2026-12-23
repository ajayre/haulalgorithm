using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HaulBuilder
{
/// <summary>
/// Builds production coverage, forward-only connectors, lifecycle guidance, and diagnostics.
/// </summary>
static public class GuidancePlanner
{
    private const Int32 MAX_PAIRED_CANDIDATE_ATTEMPTS = 72 * 72;
    private const Int32 MAX_BACKTRACK_CANDIDATE_ATTEMPTS = 250000;
    private const Int32 MAX_INITIAL_CUT_CANDIDATE_ATTEMPTS = 6;
    private const Int32 DIAGNOSTIC_ROUTE_LIMIT = 20;
    private const Double ENDPOINT_MATCH_TOLERANCE_M = 0.01;
    private const Int32 CANDIDATE_PROGRESS_INTERVAL = 10000;
    private const Int32 OMISSION_PROGRESS_INTERVAL = 25;
    private static readonly AsyncLocal<GeometrySettings?> CurrentGeometry =
        new AsyncLocal<GeometrySettings?>();
    private static readonly AsyncLocal<CancellationToken> CurrentCancellation =
        new AsyncLocal<CancellationToken>();

    /// <summary>Throws when the active guidance-build cancellation token is set.</summary>
    private static void ThrowIfCancellationRequested
        (
        )
    {
        CurrentCancellation.Value.ThrowIfCancellationRequested();
    }

    /// <summary>One invocation's user-configured guidance geometry.</summary>
    private sealed class GeometrySettings
    {
        /// <summary>Initializes one geometry configuration.</summary>
        public GeometrySettings
            (
            Double MinimumRadiusM,
            Double PreferredLineupM,
            Double MinimumWorkLengthM
            )
        {
            this.MinimumRadiusM = MinimumRadiusM;
            this.PreferredLineupM = PreferredLineupM;
            this.MinimumWorkLengthM = MinimumWorkLengthM;
        }

        /// <summary>Gets the minimum turning radius.</summary>
        public Double MinimumRadiusM { get; }

        /// <summary>Gets the preferred straight lineup distance.</summary>
        public Double PreferredLineupM { get; }

        /// <summary>Gets the minimum blade-down cut/fill run length.</summary>
        public Double MinimumWorkLengthM { get; }
    }

    /// <summary>Gets the active or default minimum turning radius.</summary>
    private static Double PlanningMinimumRadiusM =>
        CurrentGeometry.Value?.MinimumRadiusM
        ?? Constants.DEFAULT_TURNING_CIRCLE_FT * Constants.HALF_SCALE * Constants.FEET_TO_METERS;

    /// <summary>Gets the active or default lineup distance.</summary>
    private static Double PlanningPreferredLineupM =>
        CurrentGeometry.Value?.PreferredLineupM
        ?? Constants.DEFAULT_EQUIPMENT_LENGTH_FT * Constants.FEET_TO_METERS;

    /// <summary>Gets the active or default minimum blade-down work length.</summary>
    private static Double PlanningMinimumWorkLengthM =>
        CurrentGeometry.Value?.MinimumWorkLengthM
        ?? (Constants.DEFAULT_EQUIPMENT_LENGTH_FT
            * Constants.HALF_SCALE
            * Constants.FEET_TO_METERS);

    /// <summary>
    /// Plans coverage using the active minimum blade-down work length.
    /// </summary>
    /// <param name="Cells">Allocated cells and depths.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="BladeM">Blade width in metres.</param>
    /// <param name="OrientStartXy">Optional approach anchor.</param>
        /// <param name="OrientEndXy">Optional exit anchor.</param>
        /// <param name="RibbonOrder">
        /// When true, the cell list is already a flow ribbon and must not be retiled.
        /// </param>
        /// <returns>Lowest-scoring coverage candidate.</returns>
    private static CoveragePlanner.PlanResult PlanCoverage
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        (Double X, Double Y)? OrientStartXy = null,
        (Double X, Double Y)? OrientEndXy = null,
        Boolean RibbonOrder = false
        )
    {
        // A flow ribbon is already the drive order. Retileing it into lanes
        // is what turns one curving pass into a knot of circles.
        if (RibbonOrder)
        {
            return CoveragePlanner.PlanRibbon(
                Cells,
                Grid,
                BladeM,
                PlanningMinimumRadiusM / (Constants.HALF_SCALE * Constants.FEET_TO_METERS));
        }
        // An area haul was paid for its drawn lanes. The same lanes are driven.
        CoveragePlanner.PlanResult? Paid = CoveragePlanner.PaidPlan(Cells, PlanningMinimumWorkLengthM);
        if (Paid != null)
        {
            return Paid;
        }

        return CoveragePlanner.Plan(
            Cells,
            Grid,
            BladeM,
            OrientStartXy,
            OrientEndXy,
            PlanningMinimumWorkLengthM);
    }

    /// <summary>Compact isolated-cycle feasibility used by haul allocation refinement.</summary>
    public sealed class CompactCycleResult
    {
        /// <summary>Initializes one compact-cycle feasibility result.</summary>
        public CompactCycleResult
            (
            Boolean Success,
            Int32 CutRunCount,
            Int32 FillRunCount,
            Double DistanceM,
            String FailureReason
            )
        {
            this.Success = Success;
            this.CutRunCount = CutRunCount;
            this.FillRunCount = FillRunCount;
            this.DistanceM = DistanceM;
            this.FailureReason = FailureReason;
        }

        /// <summary>Gets whether the minimum-run cut and fill geometry is feasible.</summary>
        public Boolean Success { get; }

        /// <summary>Gets the initial cut run count.</summary>
        public Int32 CutRunCount { get; }

        /// <summary>Gets the initial fill run count.</summary>
        public Int32 FillRunCount { get; }

        /// <summary>Gets compact work and connector distance.</summary>
        public Double DistanceM { get; }

        /// <summary>Gets the first failed compact-cycle requirement.</summary>
        public String FailureReason { get; }
    }

    /// <summary>Complete production guidance and timing outputs.</summary>
    public sealed class BuildResult
    {
        /// <summary>Initializes one production guidance result.</summary>
        public BuildResult
            (
            LifecyclePlanner.Result Lifecycle,
            GuidanceTiming.Result Timing,
            GuidanceResult Guidance,
            IReadOnlyList<LifecyclePlanner.PassPlan> Passes
            )
        {
            this.Lifecycle = Lifecycle;
            this.Timing = Timing;
            this.Guidance = Guidance;
            this.Passes = Passes;
            Unroutable = new List<UnroutableWork>();
            FinishingCells = new List<FinishingCell>();
        }

        /// <summary>Gets the final connected forward-only lifecycle.</summary>
        public LifecyclePlanner.Result Lifecycle { get; }

        /// <summary>Gets the detailed final-geometry timing result.</summary>
        public GuidanceTiming.Result Timing { get; }

        /// <summary>Gets the operator-facing waypoint adapter.</summary>
        public GuidanceResult Guidance { get; }

        /// <summary>Gets the final selected cut/fill sequences used by the lifecycle.</summary>
        public IReadOnlyList<LifecyclePlanner.PassPlan> Passes { get; }

        /// <summary>
        /// Gets cells that still have no route after a failed route was packed again.
        /// </summary>
        public List<UnroutableWork> Unroutable { get; }

        /// <summary>Gets how many routes guidance could not build and sent back to the pool.</summary>
        public Int32 FailedRouteCount { get; set; }

        /// <summary>Gets how many of those routes the second pack put back on the plan.</summary>
        public Int32 RepackedRouteCount { get; set; }

        /// <summary>Gets cells handed to finishing instead of a scraper route.</summary>
        public List<FinishingCell> FinishingCells { get; }
    }

    /// <summary>Builds the default production guidance and final-geometry timing.</summary>
    static public BuildResult Build
        (
        Route Route,
        Grid Grid,
        AgdField Field,
        Double HeadingDeg,
        HaulBuilderOptions Options,
        Action<String, Int32, Int32>? Progress = null,
        Action<String>? Diagnostic = null,
        CancellationToken CancellationToken = default
        )
    {
        if (Route == null) throw new ArgumentNullException(nameof(Route));
        if (Grid == null) throw new ArgumentNullException(nameof(Grid));
        if (Field == null) throw new ArgumentNullException(nameof(Field));
        if (Options == null) throw new ArgumentNullException(nameof(Options));
        Double BladeM = Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER;
        List<String> PlanningDiagnostics = new List<String>();
        // Records a diagnostic for both the result and the optional live sink.
        // Message: Human-readable planning diagnostic.
        void ReportDiagnostic(String Message)
        {
            PlanningDiagnostics.Add(Message);
            Diagnostic?.Invoke(Message);
        }
        GeometrySettings? PreviousGeometry = CurrentGeometry.Value;
        CancellationToken PreviousCancellation = CurrentCancellation.Value;
        // A guidance rebuild outside Engine.Run still has to see the same permission.
        IDisposable LeaveScope = LeaveField.Push(Options.AllowLeaveField);
        List<LifecyclePlanner.PassPlan> Passes;
        CurrentGeometry.Value = new GeometrySettings(
            Options.MinimumTurningDiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS,
            Options.EquipmentLengthFt * Constants.FEET_TO_METERS,
            Options.ResolveMinimumWorkLengthM());
        CurrentCancellation.Value = CancellationToken;
        try
        {
            CancellationToken.ThrowIfCancellationRequested();
            // Specks are merged or finished before the first sequence, so guidance does not draw them.
            SettleSpecks(Route.OrderedPasses, Grid);
            Passes = BuildWholePlanPasses(
                Route,
                Grid,
                BladeM,
                true,
                Progress: Progress,
                Diagnostic: ReportDiagnostic,
                StopOnFailure: true);
            // A route with no path is not kept. Its soil is packed once and sequenced again.
            (Passes, Int32 FailedRoutes, Int32 RepackedRoutes, List<UnroutableWork> Unroutable, List<FinishingCell> Finishing) =
                RepackFailedRoutes(
                    Route,
                    Passes,
                    Grid,
                    BladeM,
                    Options.AllowLeaveField,
                    Progress,
                    ReportDiagnostic,
                    CancellationToken);
            if (SettleSpecks(Route.OrderedPasses, Grid))
            {
                // The merge changed the route list. The plans above no longer match it.
                Passes = BuildWholePlanPasses(
                    Route,
                    Grid,
                    BladeM,
                    true,
                    Progress: Progress,
                    Diagnostic: ReportDiagnostic,
                    StopOnFailure: true);
                (Passes, FailedRoutes, RepackedRoutes, Unroutable, Finishing) =
                    RepackFailedRoutes(
                        Route,
                        Passes,
                        Grid,
                        BladeM,
                        Options.AllowLeaveField,
                        Progress,
                        ReportDiagnostic,
                        CancellationToken);
            }
            CancellationToken.ThrowIfCancellationRequested();
            // Unrecorded above is every block. Guided cut is only the plans about to be published.
            NoteFinalGuidedCut(Route, Passes, Grid);
            Action<Int32, Int32>? LifecycleProgress = Progress == null
                ? null
                : (Completed, Total) => Progress.Invoke(
                    "lifecycle",
                    Completed,
                    Total);
            LifecyclePlanner.Result Lifecycle = LifecyclePlanner.Build(
                Passes,
                true,
                Options.EquipmentLengthFt * Constants.FEET_TO_METERS,
                Options.MinimumTurningDiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS,
                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                Grid,
                Progress: LifecycleProgress,
                FillSequencesPrepared: true,
                CancellationToken: CancellationToken);
            if (!Lifecycle.Success)
            {
                String Detail = PlanningDiagnostics.LastOrDefault(Message =>
                    Message.Contains("sequence_failure", StringComparison.Ordinal))
                    ?? "No sequencing diagnostic was recorded.";
                throw new InvalidOperationException(
                    "Guidance lifecycle construction failed: "
                    + Lifecycle.FailureReason
                    + " "
                    + Detail);
            }
            GuidanceTiming.Result Timing = GuidanceTiming.Estimate(
                Lifecycle, new GuidanceTiming.Options(Options));
            GuidanceResult Guidance = BuildGuidanceResult(
                Lifecycle, Timing, Route, Grid, Field, HeadingDeg, Options);
            BuildResult Built = new BuildResult(Lifecycle, Timing, Guidance, Passes);
            Built.FailedRouteCount = FailedRoutes;
            Built.RepackedRouteCount = RepackedRoutes;
            Built.Unroutable.AddRange(Unroutable);
            Built.FinishingCells.AddRange(Finishing);
            return Built;
        }
        finally
        {
            LeaveScope.Dispose();
            CurrentGeometry.Value = PreviousGeometry;
            CurrentCancellation.Value = PreviousCancellation;
        }
    }

    /// <summary>
    /// Concatenates a main guidance plan with an end-of-job cleanup plan, offsets
    /// cleanup route numbers, and rebuilds timing plus waypoint export.
    /// </summary>
    /// <param name="Head">Main-job guidance plan.</param>
    /// <param name="Tail">Cleanup guidance plan whose route numbers start at 1.</param>
    /// <param name="CombinedRoute">Full route including appended cleanup passes.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="Field">AGD field model.</param>
    /// <param name="HeadingDeg">Lane axis heading.</param>
    /// <param name="Options">Production options for retiming.</param>
    /// <param name="HeadPassCount">Number of main-job passes the head plan was guided with.</param>
    /// <param name="RemovedHeadPasses">
    /// 1-based main-job passes, ascending, whose soil cleanup took. They are not on <paramref name="CombinedRoute"/>,
    /// so their driving is removed and the passes after them move up.
    /// </param>
    /// <returns>Merged guidance build result.</returns>
    static public BuildResult Concatenate
        (
        BuildResult Head,
        BuildResult Tail,
        Route CombinedRoute,
        Grid Grid,
        AgdField Field,
        Double HeadingDeg,
        HaulBuilderOptions Options,
        Int32 HeadPassCount,
        IReadOnlyList<Int32> RemovedHeadPasses
        )
    {
        if (Head == null)
        {
            throw new ArgumentNullException(nameof(Head));
        }
        if (Tail == null)
        {
            throw new ArgumentNullException(nameof(Tail));
        }
        if (CombinedRoute == null)
        {
            throw new ArgumentNullException(nameof(CombinedRoute));
        }
        if (Grid == null)
        {
            throw new ArgumentNullException(nameof(Grid));
        }
        if (Field == null)
        {
            throw new ArgumentNullException(nameof(Field));
        }
        if (Options == null)
        {
            throw new ArgumentNullException(nameof(Options));
        }
        if (HeadPassCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(HeadPassCount));
        }
        if (RemovedHeadPasses == null)
        {
            throw new ArgumentNullException(nameof(RemovedHeadPasses));
        }

        Double DiameterFt = Options.MinimumTurningDiameterFt > 0.0
            ? Options.MinimumTurningDiameterFt
            : Constants.DEFAULT_TURNING_CIRCLE_FT;
        Double StitchRadiusM = DiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
        List<LifecyclePlanner.Segment> Segments =
            new List<LifecyclePlanner.Segment>(Head.Lifecycle.Segments);
        LifecycleJoinRepair.RemoveHauls(Segments, RemovedHeadPasses, StitchRadiusM, Grid);
        Int32 TailOffset = HeadPassCount - RemovedHeadPasses.Count;
        // Intent: cleanup was planned as its own 1..N route; renumber onto the job tail.
        foreach (LifecyclePlanner.Segment Segment in Tail.Lifecycle.Segments)
        {
            if (Segment.RouteNumber > 0)
            {
                Segment.RouteNumber += TailOffset;
            }
        }
        Segments.AddRange(Tail.Lifecycle.Segments);
        // The stitch between the main plan and the cleanup plan is a new join.
        // Repair it the same way each half was repaired, before the hours are timed.
        List<LifecyclePlanner.Segment>? Forbidden = null;
        if ((Head.Lifecycle.LeavingForbiddenSegments != null)
            && (Tail.Lifecycle.LeavingForbiddenSegments != null))
        {
            // The shadow halves already refused leaving curves. The stitch join is refused the same way.
            List<LifecyclePlanner.Segment> TailShadow =
                LifecycleJoinRepair.CloneSegments(Tail.Lifecycle.LeavingForbiddenSegments);
            for (Int32 Index = 0; Index < TailShadow.Count; Index += 1)
            {
                if (TailShadow[Index].RouteNumber > 0)
                {
                    TailShadow[Index].RouteNumber += TailOffset;
                }
            }

            Forbidden = LifecycleJoinRepair.CloneSegments(Head.Lifecycle.LeavingForbiddenSegments);
            using (LeaveFieldMeasure.ForbidLeaving())
            {
                LifecycleJoinRepair.RemoveHauls(Forbidden, RemovedHeadPasses, StitchRadiusM, Grid);
            }

            Forbidden.AddRange(TailShadow);
        }

        LifecycleJoinRepair.Apply(Segments, StitchRadiusM, Grid);
        if (Forbidden != null)
        {
            using (LeaveFieldMeasure.ForbidLeaving())
            {
                LifecycleJoinRepair.Apply(Forbidden, StitchRadiusM, Grid);
            }
        }

        // The stitch repair can lengthen the join. Hours are checked against the repaired centreline.
        LifecyclePlanner.Result Lifecycle = new LifecyclePlanner.Result(
            Head.Lifecycle.Success && Tail.Lifecycle.Success,
            Segments,
            Head.Lifecycle.ManualAssistCount + Tail.Lifecycle.ManualAssistCount,
            LifecyclePlanner.TotalDistance(Segments),
            Head.Lifecycle.Success
                ? Tail.Lifecycle.FailureReason
                : Head.Lifecycle.FailureReason);
        Lifecycle.LeavingForbiddenSegments = Forbidden;
        GuidanceTiming.Result Timing = GuidanceTiming.Estimate(
            Lifecycle, new GuidanceTiming.Options(Options));
        GuidanceResult Guidance = BuildGuidanceResult(
            Lifecycle, Timing, CombinedRoute, Grid, Field, HeadingDeg, Options);
        List<LifecyclePlanner.PassPlan> Passes =
            new List<LifecyclePlanner.PassPlan>(Head.Passes);
        for (Int32 Index = RemovedHeadPasses.Count - 1; Index >= 0; Index -= 1)
        {
            Passes.RemoveAt(RemovedHeadPasses[Index] - 1);
        }

        Passes.AddRange(Tail.Passes);
        BuildResult Merged = new BuildResult(Lifecycle, Timing, Guidance, Passes);
        Merged.FailedRouteCount = Head.FailedRouteCount + Tail.FailedRouteCount;
        Merged.RepackedRouteCount = Head.RepackedRouteCount + Tail.RepackedRouteCount;
        Merged.Unroutable.AddRange(Head.Unroutable);
        Merged.Unroutable.AddRange(Tail.Unroutable);
        Merged.FinishingCells.AddRange(Head.FinishingCells);
        Merged.FinishingCells.AddRange(Tail.FinishingCells);
        return Merged;
    }

    /// <summary>
    /// Takes hauls that cannot carry a load out of a finished plan. Their cells go to finishing.
    /// </summary>
    /// <param name="Source">Finished guidance plan, aligned with <paramref name="Route"/>.</param>
    /// <param name="Route">Published route. Not changed.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="Field">AGD field model.</param>
    /// <param name="HeadingDeg">Lane axis heading.</param>
    /// <param name="Options">Production options for retiming.</param>
    /// <returns>The plan and the route without those hauls. The inputs when every haul carries a load.</returns>
    static internal (BuildResult Plan, Route Route) RemoveHalfDrivenHauls
        (
        BuildResult Source,
        Route Route,
        Grid Grid,
        AgdField Field,
        Double HeadingDeg,
        HaulBuilderOptions Options
        )
    {
        List<Int32> Removed = new List<Int32>();
        for (Int32 Index = 0; Index < Route.OrderedPasses.Count; Index += 1)
        {
            Pass Pass = Route.OrderedPasses[Index];
            if ((Index < Source.Passes.Count)
                && FailedRouteRepacker.CannotCarryALoad(Source.Passes[Index], Pass))
            {
                Removed.Add(Index + 1);
            }
        }

        return RemoveHauls(Source, Route, Removed, Grid, Field, HeadingDeg, Options);
    }

    /// <summary>
    /// Takes hauls off a guided plan, joins the drive over each gap, and hands their soil to finishing.
    /// </summary>
    /// <param name="Source">Guided plan aligned with the route.</param>
    /// <param name="Route">Route the plan was built for.</param>
    /// <param name="Removed">1-based hauls to take off, ascending.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="Field">AGD field model.</param>
    /// <param name="HeadingDeg">Lane axis heading.</param>
    /// <param name="Options">Production options for retiming.</param>
    /// <returns>The plan and route that remain. The same objects when nothing is removed.</returns>
    static internal (BuildResult Plan, Route Route) RemoveHauls
        (
        BuildResult Source,
        Route Route,
        List<Int32> Removed,
        Grid Grid,
        AgdField Field,
        Double HeadingDeg,
        HaulBuilderOptions Options
        )
    {
        if (Removed.Count == 0)
        {
            return (Source, Route);
        }

        HashSet<Int32> Gone = new HashSet<Int32>(Removed);
        List<Pass> Kept = new List<Pass>();
        for (Int32 Index = 0; Index < Route.OrderedPasses.Count; Index += 1)
        {
            if (!Gone.Contains(Index + 1))
            {
                Kept.Add(Route.OrderedPasses[Index]);
            }
        }

        Route KeptRoute = new Route(
            Enumerable.Range(0, Kept.Count).ToList(),
            Kept,
            Route.TotalDeadheadM);
        // An empty tail reuses the removal and retiming the cleanup join already does.
        LifecyclePlanner.Result NoTail = new LifecyclePlanner.Result(
            true, new List<LifecyclePlanner.Segment>(), 0, 0.0, String.Empty);
        NoTail.LeavingForbiddenSegments = new List<LifecyclePlanner.Segment>();
        BuildResult Output = Concatenate(
            Source,
            new BuildResult(NoTail, Source.Timing, Source.Guidance, new List<LifecyclePlanner.PassPlan>()),
            KeptRoute,
            Grid,
            Field,
            HeadingDeg,
            Options,
            Route.OrderedPasses.Count,
            Removed);
        Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
        foreach (Int32 Number in Removed)
        {
            Pass Pass = Route.OrderedPasses[Number - 1];
            HandToFinishing(Output.FinishingCells, HaulLaneBuilder.WorkKind.Cut, Pass.CutCells, CutPer);
            HandToFinishing(Output.FinishingCells, HaulLaneBuilder.WorkKind.Fill, Pass.FillCells, CutPer * Grid.Compaction);
        }

        return (Output, KeptRoute);
    }

    /// <summary>
    /// Applies buffered static and per-route obstacles to an existing exact
    /// guidance plan, then retimes the resulting final geometry.
    /// </summary>
    static public (BuildResult Plan, GuidanceObstacleRouter.Result Routing)
        ApplyObstacleRouting
        (
        BuildResult Source,
        Route Route,
        Grid Grid,
        AgdField Field,
        Double HeadingDeg,
        HaulBuilderOptions Options,
        ObstacleField? StaticObstacles = null,
        IReadOnlyDictionary<Int32, ObstacleField>? PerRouteObstacles = null
        )
    {
        if (Source == null) throw new ArgumentNullException(nameof(Source));
        GuidanceObstacleRouter.Result Routed = GuidanceObstacleRouter.Apply(
            Source.Lifecycle,
            Grid,
            Options.MinimumTurningDiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS,
            StaticObstacles,
            PerRouteObstacles);
        if (ReferenceEquals(Routed.Lifecycle, Source.Lifecycle))
        {
            return (Source, Routed);
        }
        GuidanceTiming.Result Timing = GuidanceTiming.Estimate(
            Routed.Lifecycle, new GuidanceTiming.Options(Options));
        GuidanceResult Guidance = BuildGuidanceResult(
            Routed.Lifecycle, Timing, Route, Grid, Field, HeadingDeg, Options);
        Routed.Lifecycle.LeavingForbiddenSegments = Source.Lifecycle.LeavingForbiddenSegments;
        BuildResult Rerouted = new BuildResult(
            Routed.Lifecycle,
            Timing,
            Guidance,
            Source.Passes);
        Rerouted.FailedRouteCount = Source.FailedRouteCount;
        Rerouted.RepackedRouteCount = Source.RepackedRouteCount;
        Rerouted.Unroutable.AddRange(Source.Unroutable);
        Rerouted.FinishingCells.AddRange(Source.FinishingCells);
        return (Rerouted, Routed);
    }

    /// <summary>Adapts lifecycle geometry to the established waypoint export model.</summary>
    private static GuidanceResult BuildGuidanceResult
        (
        LifecyclePlanner.Result Lifecycle,
        GuidanceTiming.Result Timing,
        Route Route,
        Grid Grid,
        AgdField Field,
        Double HeadingDeg,
        HaulBuilderOptions Options
        )
    {
        List<GuidancePoint> Points = new List<GuidancePoint>();
        Double[] CutDepthM = Route.OrderedPasses
            .Select(Pass => AverageDepth(Pass.CutCells)).ToArray();
        Double[] FillDepthM = Route.OrderedPasses
            .Select(Pass => AverageDepth(Pass.FillCells)).ToArray();
        Boolean HasPending = false;
        Boolean HasPreviousPoint = false;
        (Double X, Double Y) PreviousPoint = (0.0, 0.0);
        (Double X, Double Y) PendingPoint = (0.0, 0.0);
        Int32 PendingPassNo = 1;
        String PendingAction = "START";
        String PendingBlade = "UP";
        Double PendingDepthMm = 0.0;
        Double PendingSegmentM = 0.0;
        Double PendingCumulativeM = 0.0;
        Double CumulativeM = 0.0;
        Int32 TurnCount = 0;
        Double TurnAngleRad = 0.0;

        // Appends one waypoint while preserving segment and turn metrics.
        // Point, pass, action, blade, and depth describe the waypoint to append.
        void AppendPoint
            (
            (Double X, Double Y) Point,
            Int32 PassNo,
            String Action,
            String Blade,
            Double DepthMm
            )
        {
            if (!HasPending)
            {
                HasPending = true;
                PendingPoint = Point;
                PendingPassNo = PassNo;
                PendingAction = "START";
                PendingBlade = "UP";
                PendingDepthMm = 0.0;
                return;
            }
            Double SegmentM = Distance(PendingPoint, Point);
            if (SegmentM <= Constants.NUMERIC_COMPARISON_TOLERANCE) return;
            if (HasPreviousPoint)
            {
                Double ChangeDeg = HeadingChangeDeg(
                    PreviousPoint, PendingPoint, Point);
                if (ChangeDeg >= HaulSettingConstants.WaypointTurnThresholdDeg)
                {
                    TurnCount += 1;
                    TurnAngleRad += ChangeDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
                }
            }
            (Double Lat, Double Lon) LatLon =
                Field.LatLonFromUtm(PendingPoint.X, PendingPoint.Y);
            Points.Add(new GuidancePoint(
                Points.Count + 1,
                PendingPassNo,
                PendingAction,
                PendingBlade,
                PendingPoint.X,
                PendingPoint.Y,
                LatLon.Lat,
                LatLon.Lon,
                PendingDepthMm,
                BearingDeg(PendingPoint, Point),
                PendingSegmentM,
                PendingCumulativeM,
                GuidanceInstruction(PendingAction, PendingDepthMm)));
            PreviousPoint = PendingPoint;
            HasPreviousPoint = true;
            CumulativeM += SegmentM;
            PendingPoint = Point;
            PendingPassNo = PassNo;
            PendingAction = Action;
            PendingBlade = Blade;
            PendingDepthMm = DepthMm;
            PendingSegmentM = SegmentM;
            PendingCumulativeM = CumulativeM;
        }

        Double ReturnDistanceM = 0.0;
        Double HaulDistanceM = 0.0;
        Double CutDistanceM = 0.0;
        Double FillDistanceM = 0.0;
        Double GradeDistanceM = 0.0;
        Double RepositionDistanceM = 0.0;
        foreach (LifecyclePlanner.Segment Segment in Lifecycle.Segments)
        {
            Int32 PassNo = Math.Max(1, Segment.RouteNumber);
            String Action = GuidanceAction(Segment);
            String Blade = Segment.BladeDown ? "DOWN" : "UP";
            Int32 DepthIndex = Math.Min(
                Math.Max(0, PassNo - 1), Math.Max(0, Route.OrderedPasses.Count - 1));
            Double DepthMm = Segment.Phase switch
            {
                LifecyclePlanner.Phase.Cut when CutDepthM.Length > 0 =>
                    Constants.MILLIMETERS_PER_METER * CutDepthM[DepthIndex],
                LifecyclePlanner.Phase.Fill when FillDepthM.Length > 0 =>
                    Constants.MILLIMETERS_PER_METER * FillDepthM[DepthIndex],
                _ => 0.0,
            };
            Double SegmentDistanceM = PolylineDistance(Segment.Points);
            switch (Action)
            {
                case "CUT": CutDistanceM += SegmentDistanceM; break;
                case "FILL": FillDistanceM += SegmentDistanceM; break;
                case "GRADE": GradeDistanceM += SegmentDistanceM; break;
                case "HAUL": HaulDistanceM += SegmentDistanceM; break;
                case "RETURN": ReturnDistanceM += SegmentDistanceM; break;
                case "MOVE": RepositionDistanceM += SegmentDistanceM; break;
                case "MANUAL_MOVE": RepositionDistanceM += SegmentDistanceM; break;
            }
            for (Int32 PointIndex = 0;
                PointIndex < Segment.Points.Count;
                PointIndex += 1)
            {
                AppendPoint(
                    Segment.Points[PointIndex], PassNo, Action, Blade, DepthMm);
            }
        }
        if (HasPending)
        {
            (Double Lat, Double Lon) LatLon =
                Field.LatLonFromUtm(PendingPoint.X, PendingPoint.Y);
            Points.Add(new GuidancePoint(
                Points.Count + 1,
                PendingPassNo,
                PendingAction,
                PendingBlade,
                PendingPoint.X,
                PendingPoint.Y,
                LatLon.Lat,
                LatLon.Lon,
                PendingDepthMm,
                0.0,
                PendingSegmentM,
                PendingCumulativeM,
                GuidanceInstruction(PendingAction, PendingDepthMm)));
        }
        return new GuidanceResult(
            Points,
            Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
            Grid.GridSizeM,
            HeadingDeg,
            Route.OrderedPasses.Count,
            ReturnDistanceM,
            HaulDistanceM,
            CutDistanceM,
            FillDistanceM,
            GradeDistanceM,
            RepositionDistanceM,
            CutDistanceM,
            FillDistanceM,
            Route.OrderedPasses.Sum(Pass => Pass.HaulDistanceM),
            TurnCount,
            TurnAngleRad,
            0);
    }

    /// <summary>Maps a lifecycle segment to an established waypoint action.</summary>
    private static String GuidanceAction
        (
        LifecyclePlanner.Segment Segment
        )
    {
        return Segment.Phase switch
        {
            LifecyclePlanner.Phase.Start => "START",
            LifecyclePlanner.Phase.Cut => "CUT",
            LifecyclePlanner.Phase.Fill => "FILL",
            LifecyclePlanner.Phase.Grade => "GRADE",
            LifecyclePlanner.Phase.ManualAssist => "MANUAL_MOVE",
            _ => Segment.Loaded ? "HAUL" : "RETURN",
        };
    }

    /// <summary>Returns concise operator text for one exported action.</summary>
    private static String GuidanceInstruction
        (
        String Action,
        Double DepthMm
        )
    {
        return Action switch
        {
            "CUT" => String.Format(
                CultureInfo.InvariantCulture, "Cut approximately {0:F0} mm", DepthMm),
            "FILL" => String.Format(
                CultureInfo.InvariantCulture, "Fill approximately {0:F0} mm", DepthMm),
            "GRADE" => "Grade the completed fill",
            "HAUL" => "Travel loaded",
            "RETURN" => "Travel unloaded",
            "MOVE" => "Operator-supervised guidance",
            "MANUAL_MOVE" =>
                "MANUAL MOVE: operator must verify and drive clear of obstruction",
            _ => "Begin guidance",
        };
    }

    /// <summary>Returns mean absolute work depth for one route allocation.</summary>
    private static Double AverageDepth
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
        )
    {
        return Cells.Count == 0
            ? 0.0
            : Cells.Average(Cell => Math.Abs(Cell.DepthM));
    }

    /// <summary>
    /// Tests whether one allocation retains its minimum-run geometry through the
    /// immutable cut-to-fill and grade-return guidance rules.
    /// </summary>
    static public CompactCycleResult EvaluateCompactCycle
        (
        Pass Pass,
        Grid Grid,
        Double BladeM,
        Boolean GradeReturn,
        Double? MinimumWorkLengthM = null
        )
    {
        if (Pass == null) throw new ArgumentNullException(nameof(Pass));
        if (Grid == null) throw new ArgumentNullException(nameof(Grid));
        // Null inherits the ambient engine minimum so compact preflight matches
        // production guidance; an explicit value overrides that scope.
        CoveragePlanner.PlanResult Cut = Pass.RibbonOrder
            ? CoveragePlanner.PlanRibbon(
                Pass.CutCells,
                Grid,
                BladeM,
                PlanningMinimumRadiusM / (Constants.HALF_SCALE * Constants.FEET_TO_METERS))
            : CoveragePlanner.Plan(
                Pass.CutCells,
                Grid,
                BladeM,
                null,
                Pass.FillStartXy,
                MinimumWorkLengthM);
        (Double X, Double Y)? FillAnchor = Cut.Runs.Count == 0
            ? null
            : Cut.Runs[Cut.Runs.Count - 1].EndXy;
        CoveragePlanner.PlanResult Fill = Pass.RibbonOrder
            ? CoveragePlanner.PlanRibbon(
                Pass.FillCells,
                Grid,
                BladeM,
                PlanningMinimumRadiusM / (Constants.HALF_SCALE * Constants.FEET_TO_METERS))
            : CoveragePlanner.Plan(
                Pass.FillCells,
                Grid,
                BladeM,
                FillAnchor,
                null,
                MinimumWorkLengthM);
        // A ribbon is one flowing pass. Peeling a short tip would break it.
        if (!Pass.RibbonOrder)
        {
            (Cut, Fill) = CoveragePlanner.BalanceShortRunVolumes(
                Cut, Fill, Grid, MinimumWorkLengthM);
        }
        RunSequencer.Result FillSequence = BuildSequence(Fill.Runs, Grid);
        if (!FillSequence.Success)
        {
            return new CompactCycleResult(
                false,
                Cut.Runs.Count,
                Fill.Runs.Count,
                Double.PositiveInfinity,
                "FILL_SEQUENCE");
        }
        ConnectorPlanner.Pose? FillEntry = FillSequence.Runs.Count == 0
            ? null
            : FillSequence.Runs[0].EntryPose;
        RunSequencer.Result CutSequence = BuildSequence(
            Cut.Runs, Grid, null, FillEntry);
        if (!CutSequence.Success)
        {
            return new CompactCycleResult(
                false,
                Cut.Runs.Count,
                Fill.Runs.Count,
                Double.PositiveInfinity,
                "CUT_SEQUENCE");
        }
        if ((CutSequence.Runs.Count > 0) && (Fill.Runs.Count > 0))
        {
            ConnectorPlanner.Pose CutExit = CutSequence.Runs[
                CutSequence.Runs.Count - 1].ExitPose;
            FillSequence = BuildSequence(
                Fill.Runs, Grid, CutExit, null);
            if (GradeReturn
                && FillSequence.Success
                && (FillSequence.Runs.Count > 1))
            {
                FillSequence = LifecyclePlanner.BuildContinuousFillSequence(
                    FillSequence,
                    CutExit,
                    PlanningMinimumRadiusM,
                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                    Grid);
            }
        }
        if (!FillSequence.Success
            || !SequencesConnect(CutSequence, FillSequence, Grid))
        {
            return new CompactCycleResult(
                false,
                Cut.Runs.Count,
                Fill.Runs.Count,
                Double.PositiveInfinity,
                "CUT_TO_FILL");
        }
        if (GradeReturn && !SupportsGradeReturn(
            FillSequence,
            Grid,
            FillSequencePrepared: true))
        {
            return new CompactCycleResult(
                false,
                Cut.Runs.Count,
                Fill.Runs.Count,
                Double.PositiveInfinity,
                "GRADE_RETURN");
        }
        Double DistanceM = Cut.WorkDistanceM
            + Fill.WorkDistanceM
            + CutSequence.ConnectorDistanceM
            + FillSequence.ConnectorDistanceM;
        if ((CutSequence.Runs.Count > 0) && (FillSequence.Runs.Count > 0))
        {
            TransitPlanner.Result Connector = TransitPlanner.Connect(
                CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose,
                FillSequence.Runs[0].EntryPose,
                PlanningMinimumRadiusM,
                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                Grid);
            if (Connector.Success) DistanceM += Connector.LengthM;
        }
        if (GradeReturn) DistanceM += Fill.WorkDistanceM;
        return new CompactCycleResult(
            true,
            Cut.Runs.Count,
            Fill.Runs.Count,
            DistanceM,
            String.Empty);
    }

    /// <summary>
    /// Builds isolated straight coverage and sequences for every ordered TheShop2 pass.
    /// </summary>
    /// <summary>
    /// Merges routes under one percent of the bowl into a route that passes nearby,
    /// or hands them to the finishing pass when every cell is inside the land-plane band.
    /// </summary>
    /// <param name="Passes">Routes in drive order. Updated in place.</param>
    /// <param name="Grid">Field grid.</param>
    /// <returns>True when a route was merged or finished.</returns>
    private static Boolean SettleSpecks
        (
        List<Pass> Passes,
        Grid Grid
        )
    {
        if (!(SmallLoadRules.BowlBcy > 0.0))
        {
            return false;
        }

        return SpeckSettler.Settle(
            Passes,
            Grid,
            SmallLoadRules.BowlBcy,
            SmallLoadRules.ReachMetres(SmallLoadRules.MultiPassReachFt, 0.0),
            SmallLoadRules.LandPlaneMaxMoveM);
    }

    /// <summary>
    /// Removes routes guidance could not build, packs their soil once, and
    /// sequences that pack. A second failure is reported and not kept.
    /// </summary>
    /// <param name="Route">Route being built. Failed passes are removed and survivors appended.</param>
    /// <param name="Passes">Pass plans aligned with the route before this call.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="BladeM">Blade width in metres.</param>
    /// <param name="LeaveFieldAllowed">True when a path may leave the field.</param>
    /// <param name="Progress">Optional guidance progress sink.</param>
    /// <param name="Diagnostic">Optional diagnostic sink.</param>
    /// <param name="CancellationToken">Cancellation token.</param>
    /// <returns>The plans that still have a path, how many routes failed, how many were packed back, and the cells still loose.</returns>
    private static (
        List<LifecyclePlanner.PassPlan> Plans,
        Int32 FailedRoutes,
        Int32 RepackedRoutes,
        List<UnroutableWork> Unroutable,
        List<FinishingCell> Finishing)
        RepackFailedRoutes
        (
        Route Route,
        List<LifecyclePlanner.PassPlan> Passes,
        Grid Grid,
        Double BladeM,
        Boolean LeaveFieldAllowed,
        Action<String, Int32, Int32>? Progress,
        Action<String>? Diagnostic,
        CancellationToken CancellationToken
        )
    {
        List<UnroutableWork> Unroutable = new List<UnroutableWork>();
        FailedRouteRepacker.Taken Taken = FailedRouteRepacker.TakeUnbuilt(
            Route,
            Passes,
            LeaveFieldAllowed);
        List<FinishingCell> Finishing = new List<FinishingCell>();
        if (Taken.FailedCount == 0)
        {
            return (Passes, 0, 0, Unroutable, Finishing);
        }

        CancellationToken.ThrowIfCancellationRequested();
        // The failed slots are gone. The list object stays, so the caller still holds it.
        Route.OrderedPasses.Clear();
        Route.OrderedPasses.AddRange(Taken.Passes);
        Route.Order = Enumerable.Range(0, Taken.Passes.Count).ToList();

        Double BowlBcy = SmallLoadRules.BowlBcy;
        Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
        Double FillPer = CutPer * Grid.Compaction;
        if (!(BowlBcy > 0.0))
        {
            // No bowl means the packer cannot build a trip. Report the soil and stop.
            AddUnroutable(Unroutable, HaulLaneBuilder.WorkKind.Cut, Taken.Cut, Taken.CutReason, CutPer);
            AddUnroutable(Unroutable, HaulLaneBuilder.WorkKind.Fill, Taken.Fill, Taken.FillReason, FillPer);
            return (Taken.Plans, Taken.FailedCount, 0, Unroutable, Finishing);
        }

        Double ReachM = SmallLoadRules.ReachMetres(SmallLoadRules.MultiPassReachFt, 0.0);
        // Failed-route scraps inside the residue line are finished. They are not another haul.
        Double FinishM = SmallLoadRules.FinishToleranceM;
        Taken.Cut = GradeWork.OnlyPastFinishLine(Taken.Cut, FinishM);
        Taken.Fill = GradeWork.OnlyPastFinishLine(Taken.Fill, FinishM);
        LeftoverPacker.CellPackResult Packed = LeftoverPacker.PackCells(
            Grid,
            Taken.Cut,
            Taken.Fill,
            BowlBcy,
            ReachM);
        // Depth the first pack shaved off still has no blade-down run. Pack it once more.
        if ((Packed.UnusedCut.Count > 0) || (Packed.UnusedFill.Count > 0))
        {
            LeftoverPacker.CellPackResult AgainPacked = LeftoverPacker.PackCells(
                Grid,
                Packed.UnusedCut,
                Packed.UnusedFill,
                BowlBcy,
                ReachM);
            Packed.Passes.AddRange(AgainPacked.Passes);
            Packed = new LeftoverPacker.CellPackResult(
                Packed.Passes,
                Packed.AssignedCutBcy + AgainPacked.AssignedCutBcy,
                AgainPacked.UnusedCut,
                AgainPacked.UnusedFill);
        }

        // What the packer did not take is a long straight sweep, or finishing.
        // It is not its own one-cell trip.
        CleanupSweeps.Outcome Swept = CleanupSweeps.Build(
            Grid,
            Packed.UnusedCut,
            Packed.UnusedFill,
            CleanupSweeps.ApproachHeadingDeg(Route.OrderedPasses, Grid),
            SmallLoadRules.TurningRadiusM,
            BladeM,
            SmallLoadRules.MaxCleanupSweeps,
            BowlBcy);
        Packed.Passes.AddRange(Swept.Passes);
        Finishing.AddRange(Swept.Finishing);

        if (SmallLoadRules.PublishFloor > 0.0)
        {
            // A failed route can pack back into a haul under the floor.
            // That haul is not guided, and its cells stay on the grid.
            MinimumLoadGate.DropResult Dropped = MinimumLoadGate.Drop(
                Packed.Passes,
                BowlBcy,
                SmallLoadRules.PublishFloor);
            SmallLoadRules.AddUnpublished(Dropped.Count, Dropped.LoadBcy);
        }

        Int32 Repacked = 0;
        if (Packed.Passes.Count > 0)
        {
            Route Scratch = new Route(
                Enumerable.Range(0, Packed.Passes.Count).ToList(),
                Packed.Passes,
                0.0);
            List<LifecyclePlanner.PassPlan> Second = BuildWholePlanPasses(
                Scratch,
                Grid,
                BladeM,
                true,
                Progress: Progress,
                Diagnostic: Diagnostic,
                StopOnFailure: true);
            FailedRouteRepacker.Taken Again = FailedRouteRepacker.TakeUnbuilt(
                Scratch,
                Second,
                LeaveFieldAllowed);
            // A sweep the sequencer cannot drive is finishing work, not another short trip.
            HandToFinishing(Finishing, HaulLaneBuilder.WorkKind.Cut, Again.Cut, CutPer);
            HandToFinishing(Finishing, HaulLaneBuilder.WorkKind.Fill, Again.Fill, FillPer);
            Route.OrderedPasses.AddRange(Again.Passes);
            Taken.Plans.AddRange(Again.Plans);
            Repacked = Again.Passes.Count;
            Route.Order = Enumerable.Range(0, Route.OrderedPasses.Count).ToList();
        }

        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "failed_route_repack failed={0} rebuilt={1} unroutable_cells={2} finishing_cells={3}",
            Taken.FailedCount,
            Repacked,
            Unroutable.Count,
            Finishing.Count));
        return (Taken.Plans, Taken.FailedCount, Repacked, Unroutable, Finishing);
    }

    /// <summary>
    /// Records leftover depth as finishing work. These cells are not scraper routes.
    /// </summary>
    /// <param name="Output">Finishing list being filled.</param>
    /// <param name="Kind">Cut or fill.</param>
    /// <param name="Cells">Depth that could not be driven.</param>
    /// <param name="BcyPerMetre">Bank cubic yards of one metre of depth.</param>
    private static void HandToFinishing
        (
        List<FinishingCell> Output,
        HaulLaneBuilder.WorkKind Kind,
        IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Double BcyPerMetre
        )
    {
        if ((Cells == null) || (Cells.Count == 0))
        {
            return;
        }

        Dictionary<(Int32 Bx, Int32 By), Double> Depth =
            new Dictionary<(Int32 Bx, Int32 By), Double>();
        foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
        {
            if (!(Entry.DepthM > 0.0))
            {
                continue;
            }

            Depth.TryGetValue(Entry.Cell, out Double Have);
            Depth[Entry.Cell] = Have + Entry.DepthM;
        }

        foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Depth)
        {
            Output.Add(new FinishingCell(
                Entry.Key.Bx,
                Entry.Key.By,
                Kind,
                Entry.Value,
                Entry.Value * BcyPerMetre));
        }
    }

    /// <summary>
    /// Adds one report line per cell that still has depth.
    /// </summary>
    /// <param name="Output">Report being filled.</param>
    /// <param name="Kind">Cut or fill.</param>
    /// <param name="Cells">Depth that could not be routed.</param>
    /// <param name="Reasons">Reason by cell. A missing cell is reported as other.</param>
    /// <param name="BcyPerMetre">Bank cubic yards of one metre of depth.</param>
    private static void AddUnroutable
        (
        List<UnroutableWork> Output,
        HaulLaneBuilder.WorkKind Kind,
        IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Dictionary<(Int32 Bx, Int32 By), String> Reasons,
        Double BcyPerMetre
        )
    {
        if ((Cells == null) || (Cells.Count == 0))
        {
            return;
        }

        Dictionary<(Int32 Bx, Int32 By), Double> Depth =
            new Dictionary<(Int32 Bx, Int32 By), Double>();
        foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
        {
            if (Entry.DepthM <= 0.0)
            {
                continue;
            }

            Depth.TryGetValue(Entry.Cell, out Double Have);
            Depth[Entry.Cell] = Have + Entry.DepthM;
        }

        foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Depth)
        {
            String Reason = RouteFailureReasons.OTHER;
            if ((Reasons != null) && Reasons.TryGetValue(Entry.Key, out String Known) && !String.IsNullOrEmpty(Known))
            {
                Reason = Known;
            }

            Output.Add(new UnroutableWork(
                Kind,
                Entry.Key,
                Entry.Value,
                Entry.Value * BcyPerMetre,
                Reason));
        }
    }

    /// <summary>
    /// Sequences every pass on the route. A pass that cannot be connected is
    /// marked deferred and left empty so the caller can pack it again.
    /// </summary>
    /// <param name="Route">Route whose passes are sequenced.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="BladeM">Blade width in metres.</param>
    /// <param name="GradeReturn">True when each fill is followed by a grade return.</param>
    /// <param name="PassLimit">Optional cap on how many passes are sequenced.</param>
    /// <param name="Progress">Optional progress sink.</param>
    /// <param name="Diagnostic">Optional diagnostic sink.</param>
    /// <param name="StopOnFailure">Kept for callers. Sequencing defers a failed pass instead of aborting.</param>
    /// <returns>One pass plan per sequenced pass.</returns>
    private static List<LifecyclePlanner.PassPlan> BuildWholePlanPasses
        (
        Route Route,
        Grid Grid,
        Double BladeM,
        Boolean GradeReturn,
        Int32? PassLimit = null,
        Action<String, Int32, Int32>? Progress = null,
        Action<String>? Diagnostic = null,
        Boolean StopOnFailure = false
        )
    {
        Int32 PassCount = PassLimit.HasValue
            ? Math.Min(Route.OrderedPasses.Count, Math.Max(0, PassLimit.Value))
            : Route.OrderedPasses.Count;
        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "whole_plan building_passes={0}",
            PassCount));
        CoveragePlanner.PlanResult?[] CutPlans =
            new CoveragePlanner.PlanResult?[PassCount];
        CoveragePlanner.PlanResult?[] FillPlans =
            new CoveragePlanner.PlanResult?[PassCount];
        RunSequencer.Result?[] PreselectedFillSequences =
            new RunSequencer.Result?[PassCount];
        String?[] Failures = new String?[PassCount];
        Int32 CoverageCompleted = 0;
        Progress?.Invoke("coverage", 0, PassCount);
        ParallelOptions ParallelOptions = new ParallelOptions
        {
            CancellationToken = CurrentCancellation.Value,
        };
        Parallel.For(0, PassCount, ParallelOptions, PassIndex =>
        {
            Pass Pass = Route.OrderedPasses[PassIndex];
            CoveragePlanner.PlanResult Cut = PlanCoverage(
                Pass.CutCells, Grid, BladeM, null, Pass.FillStartXy, Pass.RibbonOrder);
            (Double X, Double Y)? FillAnchor = Cut.Runs.Count == 0
                ? null
                : Cut.Runs[Cut.Runs.Count - 1].EndXy;
            CoveragePlanner.PlanResult Fill = PlanCoverage(
                Pass.FillCells, Grid, BladeM, FillAnchor, null, Pass.RibbonOrder);
            if (!Pass.RibbonOrder)
            {
                (Cut, Fill) = CoveragePlanner.BalanceShortRunVolumes(Cut, Fill, Grid);
            }
            CutPlans[PassIndex] = Cut;
            FillPlans[PassIndex] = Fill;
            Progress?.Invoke(
                "coverage",
                Interlocked.Increment(ref CoverageCompleted),
                PassCount);
        });
        List<LifecyclePlanner.PassPlan> Output =
            new List<LifecyclePlanner.PassPlan>(PassCount);
        ConnectorPlanner.Pose? Current = null;
        Progress?.Invoke("sequencing", 0, PassCount);
        for (Int32 PassIndex = 0; PassIndex < PassCount; PassIndex += 1)
        {
            ThrowIfCancellationRequested();
            Stopwatch PassTimer = Stopwatch.StartNew();
            Stopwatch StageTimer = Stopwatch.StartNew();
            // Reports slow per-pass stages while avoiding noise from fast stages.
            // Stage: Name of the completed planning stage.
            void ReportStage(String Stage)
            {
                if (StageTimer.Elapsed >= TimeSpan.FromSeconds(Constants.QUARTER_SCALE))
                {
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan pass_stage pass={0} stage={1} elapsed_s={2:F3}",
                        PassIndex + 1,
                        Stage,
                        StageTimer.Elapsed.TotalSeconds));
                }
                StageTimer.Restart();
            }
            CoveragePlanner.PlanResult Cut = CutPlans[PassIndex]
                ?? throw new InvalidOperationException("Parallel coverage construction omitted cut work.");
            CoveragePlanner.PlanResult Fill = FillPlans[PassIndex]
                ?? throw new InvalidOperationException("Parallel coverage construction omitted fill work.");
            if (Route.OrderedPasses[PassIndex].RibbonOrder)
            {
                // The ribbon is already the drive. Lane recovery either drops
                // the blade-down work or replaces the strip with a knot.
                RunSequencer.Result RibbonCut = SequenceRibbon(Cut.Runs, Grid, Current);
                ConnectorPlanner.Pose? RibbonFillIn = (RibbonCut.Runs.Count > 0)
                    ? RibbonCut.Runs[RibbonCut.Runs.Count - 1].ExitPose
                    : null;
                RunSequencer.Result RibbonFill = SequenceRibbon(Fill.Runs, Grid, RibbonFillIn);
                AimRibbonHaul(RibbonCut, RibbonFill);
                LifecyclePlanner.PassPlan RibbonPlan = new LifecyclePlanner.PassPlan(
                    RibbonCut,
                    RibbonFill,
                    Cut.OmittedCells,
                    Fill.OmittedCells);
                // A ribbon with nothing to drive is the same hole as a failed sequence.
                if ((RibbonCut.Runs.Count == 0) && (RibbonFill.Runs.Count == 0))
                {
                    RibbonPlan.FailureReason = String.IsNullOrEmpty(RibbonFill.FailureReason)
                        ? RibbonCut.FailureReason
                        : RibbonFill.FailureReason;
                }

                Output.Add(RibbonPlan);
                if (RibbonFill.Runs.Count > 0)
                {
                    Current = RibbonFill.Runs[RibbonFill.Runs.Count - 1].ExitPose;
                    if (GradeReturn)
                    {
                        List<RunSequencer.SequencedRun> GradeRuns =
                            LifecyclePlanner.BuildGradeRuns(
                                RibbonFill.Runs,
                                PlanningPreferredLineupM,
                                PlanningMinimumRadiusM,
                                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                                Grid);
                        Current = GradeRuns[GradeRuns.Count - 1].ExitPose;
                    }
                }
                Progress?.Invoke("sequencing", PassIndex + 1, PassCount);
                continue;
            }
            // Re-assert haul balance after any prior recovery rewrite of either side.
            (Cut, Fill) = CoveragePlanner.BalanceShortRunVolumes(Cut, Fill, Grid);
            CutPlans[PassIndex] = Cut;
            FillPlans[PassIndex] = Fill;
            Progress?.Invoke(
                String.Format(
                    CultureInfo.InvariantCulture,
                    "sequencing pass={0} cut_runs={1} fill_runs={2}",
                    PassIndex + 1,
                    Cut.Runs.Count,
                    Fill.Runs.Count),
                PassIndex,
                PassCount);
            Diagnostic?.Invoke(String.Format(
                CultureInfo.InvariantCulture,
                "whole_plan pass={0} cut_runs={1} fill_runs={2} cut_omitted={3} fill_omitted={4}",
                PassIndex + 1,
                Cut.Runs.Count,
                Fill.Runs.Count,
                Cut.OmittedCells.Count,
                Fill.OmittedCells.Count));
            RunSequencer.Result FillSequence =
                PreselectedFillSequences[PassIndex]
                ?? BuildSequence(Fill.Runs, Grid);
            if (GradeReturn && !SupportsGradeReturn(FillSequence, Grid))
            {
                foreach (CoveragePlanner.PlanResult Candidate in
                    MinimalOmissionCandidates(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM))
                {
                    RunSequencer.Result CandidateSequence =
                        BuildSequence(Candidate.Runs, Grid);
                    if (!CandidateSequence.Success
                        || !SupportsGradeReturn(CandidateSequence, Grid))
                    {
                        continue;
                    }
                    Fill = Candidate;
                    FillSequence = CandidateSequence;
                    break;
                }
            }
            ReportStage("initial_fill_and_grade_selection");
            ConnectorPlanner.Pose? FillEntry = FillSequence.Runs.Count == 0
                ? null
                : FillSequence.Runs[0].EntryPose;
            // The next cut is part of the same continuous forward-only track.
            // Anchor its ordering to the actual post-grade pose so final
            // connectivity is selected, not merely checked after the fact.
            ConnectorPlanner.Pose? CutSearchStart = Current;
            RunSequencer.Result CutSequence = BuildSequence(
                Cut.Runs, Grid, CutSearchStart, FillEntry);
            if (!CutSequence.Success || !SequencesConnect(CutSequence, FillSequence, Grid))
            {
                Int32 InitialCutCandidateIndex = 0;
                foreach (CoveragePlanner.PlanResult Candidate in
                    MinimalOmissionCandidates(
                        Route.OrderedPasses[PassIndex].CutCells,
                        Grid,
                        BladeM,
                        Current.HasValue ? (Current.Value.X, Current.Value.Y) : null,
                        FillEntry.HasValue ? (FillEntry.Value.X, FillEntry.Value.Y) : null)
                    .Take(MAX_INITIAL_CUT_CANDIDATE_ATTEMPTS))
                {
                    RunSequencer.Result CandidateSequence =
                        BuildCutSequenceWithEndpointRecovery(
                            Candidate.Runs,
                            Grid,
                            CutSearchStart,
                            FillEntry);
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan initial_cut_candidate pass={0} index={1} heading={2:F1} runs={3} success={4} connects={5} reason={6}",
                        PassIndex + 1,
                        InitialCutCandidateIndex,
                        Candidate.HeadingDeg,
                        Candidate.Runs.Count,
                        CandidateSequence.Success,
                        CandidateSequence.Success
                            && SequencesConnect(CandidateSequence, FillSequence, Grid),
                        CandidateSequence.FailureReason));
                    InitialCutCandidateIndex += 1;
                    if (!CandidateSequence.Success
                        || !SequencesConnect(CandidateSequence, FillSequence, Grid)) continue;
                    Cut = Candidate;
                    CutSequence = CandidateSequence;
                    break;
                }
            }
            ReportStage("initial_cut_selection");
            if (!CutSequence.Success || !SequencesConnect(CutSequence, FillSequence, Grid))
            {
                List<CoveragePlanner.PlanResult> FillCandidates =
                    MinimalOmissionCandidates(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM);
                List<CoveragePlanner.PlanResult> CutCandidates =
                    MinimalOmissionCandidates(
                        Route.OrderedPasses[PassIndex].CutCells,
                        Grid,
                        BladeM,
                        Current.HasValue ? (Current.Value.X, Current.Value.Y) : null,
                        null);
                Boolean SelectedPair = false;
                Int32 SelectedFillIndex = -1;
                Int32 SelectedCutIndex = -1;
                Int32 PairAttempts = 0;
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan pair_candidates pass={0} fills={1} cuts={2}",
                    PassIndex + 1,
                    FillCandidates.Count,
                    CutCandidates.Count));
                RunSequencer.Result?[] ProvisionalFillSequences =
                    new RunSequencer.Result?[FillCandidates.Count];
                List<(Int32 FillIndex, Int32 CutIndex)> CandidatePairs =
                    Enumerable.Range(
                        0,
                        CutCandidates.Count + FillCandidates.Count - 1)
                        .SelectMany(RankSum =>
                            Enumerable.Range(
                                Math.Max(0, RankSum - FillCandidates.Count + 1),
                                Math.Min(CutCandidates.Count - 1, RankSum)
                                    - Math.Max(
                                        0,
                                        RankSum - FillCandidates.Count + 1)
                                    + 1)
                                .Select(CutIndex =>
                                    (FillIndex: RankSum - CutIndex, CutIndex)))
                        .ToList();
                foreach ((Int32 FillIndex, Int32 CutIndex) Pair in CandidatePairs)
                {
                    if (PairAttempts >= MAX_PAIRED_CANDIDATE_ATTEMPTS) break;
                    PairAttempts += 1;
                    CoveragePlanner.PlanResult FillCandidate =
                        FillCandidates[Pair.FillIndex];
                    CoveragePlanner.PlanResult CutCandidate =
                        CutCandidates[Pair.CutIndex];
                    RunSequencer.Result ProvisionalFillSequence =
                        ProvisionalFillSequences[Pair.FillIndex]
                            ?? BuildSequence(FillCandidate.Runs, Grid);
                    ProvisionalFillSequences[Pair.FillIndex] =
                        ProvisionalFillSequence;
                    if (!ProvisionalFillSequence.Success
                        || (ProvisionalFillSequence.Runs.Count == 0))
                    {
                        continue;
                    }
                    ConnectorPlanner.Pose CandidateFillEntry =
                        ProvisionalFillSequence.Runs[0].EntryPose;
                    RunSequencer.Result CandidateCutSequence =
                        BuildCutSequenceWithEndpointRecovery(
                            CutCandidate.Runs,
                            Grid,
                            CutSearchStart,
                            CandidateFillEntry);
                    if (!CandidateCutSequence.Success
                        || (CandidateCutSequence.Runs.Count == 0))
                    {
                        continue;
                    }
                    ConnectorPlanner.Pose CandidateCutExit =
                        CandidateCutSequence.Runs[
                            CandidateCutSequence.Runs.Count - 1].ExitPose;
                    RunSequencer.Result CandidateFillSequence =
                        BuildSequence(
                            FillCandidate.Runs,
                            Grid,
                            CandidateCutExit,
                            null);
                    if (GradeReturn
                        && CandidateFillSequence.Success
                        && (CandidateFillSequence.Runs.Count > 1))
                    {
                        CandidateFillSequence =
                            LifecyclePlanner.BuildContinuousFillSequence(
                                CandidateFillSequence,
                                CandidateCutExit,
                                PlanningMinimumRadiusM,
                                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                                Grid);
                    }
                    if (!CandidateFillSequence.Success
                        || (GradeReturn
                            && !SupportsGradeReturn(
                                CandidateFillSequence,
                                Grid,
                                FillSequencePrepared: true))
                        || !SequencesConnect(
                            CandidateCutSequence,
                            CandidateFillSequence,
                            Grid))
                    {
                        continue;
                    }
                    Cut = CutCandidate;
                    Fill = FillCandidate;
                    CutSequence = CandidateCutSequence;
                    FillSequence = CandidateFillSequence;
                    SelectedPair = true;
                    SelectedFillIndex = Pair.FillIndex;
                    SelectedCutIndex = Pair.CutIndex;
                    break;
                }
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan pair_result pass={0} attempts={1} selected={2} fill_index={3} cut_index={4} cut_heading={5:F1} cut_runs={6} fill_heading={7:F1} fill_runs={8} truncated={9}",
                    PassIndex + 1,
                    PairAttempts,
                    SelectedPair,
                    SelectedFillIndex,
                    SelectedCutIndex,
                    SelectedCutIndex >= 0
                        ? CutCandidates[SelectedCutIndex].HeadingDeg
                        : -1.0,
                    SelectedCutIndex >= 0
                        ? CutCandidates[SelectedCutIndex].Runs.Count
                        : -1,
                    SelectedFillIndex >= 0
                        ? FillCandidates[SelectedFillIndex].HeadingDeg
                        : -1.0,
                    SelectedFillIndex >= 0
                        ? FillCandidates[SelectedFillIndex].Runs.Count
                        : -1,
                    !SelectedPair && (PairAttempts < CandidatePairs.Count)));
            }
            ReportStage("paired_cut_fill_recovery");
            if (CutSequence.Success
                && (CutSequence.Runs.Count > 0)
                && (Fill.Runs.Count > 0))
            {
                ConnectorPlanner.Pose CutExit =
                    CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose;
                ConnectorPlanner.Pose? NextWorkEntry = null;
                if ((PassIndex + 1) < PassCount)
                {
                    CoveragePlanner.PlanResult? NextCut = CutPlans[PassIndex + 1];
                    if ((NextCut != null) && (NextCut.Runs.Count > 0))
                    {
                        RunSequencer.Result NextCutSequence =
                            BuildSequence(NextCut.Runs, Grid);
                        if (NextCutSequence.Success && (NextCutSequence.Runs.Count > 0))
                        {
                            NextWorkEntry = NextCutSequence.Runs[0].EntryPose;
                        }
                    }
                    if (!NextWorkEntry.HasValue)
                    {
                        CoveragePlanner.PlanResult? NextFill =
                            FillPlans[PassIndex + 1];
                        if ((NextFill != null) && (NextFill.Runs.Count > 0))
                        {
                            RunSequencer.Result NextFillSequence =
                                BuildSequence(NextFill.Runs, Grid);
                            if (NextFillSequence.Success
                                && (NextFillSequence.Runs.Count > 0))
                            {
                                NextWorkEntry = NextFillSequence.Runs[0].EntryPose;
                            }
                        }
                    }
                }
                Double BaselineDirectionScoreM = Double.PositiveInfinity;
                Double SelectedDirectionScoreM = Double.PositiveInfinity;
                Int32 DirectionCandidatesEvaluated = 0;
                RunSequencer.Result ConnectedFillSequence = GradeReturn
                    ? SelectGradeAwareFillDirection(
                        Fill.Runs,
                        FillSequence,
                        Grid,
                        CutExit,
                        NextWorkEntry,
                        out BaselineDirectionScoreM,
                        out SelectedDirectionScoreM,
                        out DirectionCandidatesEvaluated)
                    : BuildSequence(
                        Fill.Runs, Grid, CutExit, NextWorkEntry);
                if (ConnectedFillSequence.Success
                    && (!GradeReturn || SupportsGradeReturn(
                        ConnectedFillSequence,
                        Grid,
                        FillSequencePrepared: true))
                    && SequencesConnect(CutSequence, ConnectedFillSequence, Grid)
                    && (GradeReturn
                        || !NextWorkEntry.HasValue
                        || SequenceConnectsToPose(
                            ConnectedFillSequence,
                            NextWorkEntry.Value,
                            Grid)))
                {
                    FillSequence = ConnectedFillSequence;
                }
                if (GradeReturn)
                {
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan grade_aware_fill_direction pass={0} candidates={1} baseline_m={2:F2} selected_m={3:F2} improvement_m={4:F2} entry=({5:F1},{6:F1},{7:F1}) post_grade=({8:F1},{9:F1},{10:F1})",
                        PassIndex + 1,
                        DirectionCandidatesEvaluated,
                        BaselineDirectionScoreM,
                        SelectedDirectionScoreM,
                        Double.IsFinite(BaselineDirectionScoreM)
                            && Double.IsFinite(SelectedDirectionScoreM)
                                ? BaselineDirectionScoreM
                                    - SelectedDirectionScoreM
                                : 0.0,
                        ConnectedFillSequence.Runs.Count == 0
                            ? 0.0
                            : ConnectedFillSequence.Runs[0].EntryPose.X,
                        ConnectedFillSequence.Runs.Count == 0
                            ? 0.0
                            : ConnectedFillSequence.Runs[0].EntryPose.Y,
                        ConnectedFillSequence.Runs.Count == 0
                            ? 0.0
                            : ConnectedFillSequence.Runs[0].EntryPose.HeadingDeg,
                        ConnectedFillSequence.Runs.Count == 0
                            ? 0.0
                            : ReversePose(
                                ConnectedFillSequence.Runs[0].EntryPose).X,
                        ConnectedFillSequence.Runs.Count == 0
                            ? 0.0
                            : ReversePose(
                                ConnectedFillSequence.Runs[0].EntryPose).Y,
                        ConnectedFillSequence.Runs.Count == 0
                            ? 0.0
                            : ReversePose(
                                ConnectedFillSequence.Runs[0].EntryPose)
                                .HeadingDeg));
                }
                if (((PassIndex + 1) < PassCount)
                    && ((CutPlans[PassIndex + 1]?.Runs.Count ?? 0) == 0)
                    && (FillPlans[PassIndex + 1]?.Runs.Count ?? 0) > 0
                    && TrySelectAdjacentFills(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Route.OrderedPasses[PassIndex + 1].FillCells,
                        Grid,
                        BladeM,
                        CutExit,
                        GradeReturn,
                        out CoveragePlanner.PlanResult SelectedCurrentFill,
                        out RunSequencer.Result SelectedCurrentFillSequence,
                        out CoveragePlanner.PlanResult SelectedNextFill,
                        out RunSequencer.Result SelectedNextFillSequence))
                {
                    Fill = SelectedCurrentFill;
                    FillSequence = SelectedCurrentFillSequence;
                    FillPlans[PassIndex + 1] = SelectedNextFill;
                    PreselectedFillSequences[PassIndex + 1] = SelectedNextFillSequence;
                }
            }
            ReportStage("connected_and_adjacent_fill_selection");
            if (CutSequence.Success
                && (CutSequence.Runs.Count == 0)
                && Current.HasValue
                && (Fill.Runs.Count > 0)
                && ((PassIndex + 1) < PassCount)
                && ((CutPlans[PassIndex + 1]?.Runs.Count ?? 0) == 0)
                && (FillPlans[PassIndex + 1]?.Runs.Count ?? 0) > 0
                && TrySelectAdjacentFills(
                    Route.OrderedPasses[PassIndex].FillCells,
                    Route.OrderedPasses[PassIndex + 1].FillCells,
                    Grid,
                    BladeM,
                    Current.Value,
                    GradeReturn,
                    out CoveragePlanner.PlanResult ChainedCurrentFill,
                    out RunSequencer.Result ChainedCurrentFillSequence,
                    out CoveragePlanner.PlanResult ChainedNextFill,
                    out RunSequencer.Result ChainedNextFillSequence))
            {
                Fill = ChainedCurrentFill;
                FillSequence = ChainedCurrentFillSequence;
                FillPlans[PassIndex + 1] = ChainedNextFill;
                PreselectedFillSequences[PassIndex + 1] = ChainedNextFillSequence;
            }
            if (CutSequence.Success
                && (CutSequence.Runs.Count == 0)
                && Current.HasValue
                && (Fill.Runs.Count > 0)
                && !PoseConnectsToSequence(Current.Value, FillSequence, Grid))
            {
                foreach (CoveragePlanner.PlanResult FillCandidate in
                    MinimalOmissionCandidates(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        (Current.Value.X, Current.Value.Y),
                        null))
                {
                    RunSequencer.Result CandidateFillSequence =
                        BuildSequence(FillCandidate.Runs, Grid, Current, null);
                    if (!CandidateFillSequence.Success
                        || !PoseConnectsToSequence(
                            Current.Value,
                            CandidateFillSequence,
                            Grid)
                        || (GradeReturn
                            && !SupportsGradeReturn(CandidateFillSequence, Grid)))
                    {
                        continue;
                    }
                    Fill = FillCandidate;
                    FillSequence = CandidateFillSequence;
                    break;
                }
                if (!PoseConnectsToSequence(Current.Value, FillSequence, Grid)
                    && (PassIndex > 0)
                    && (Output.Count == PassIndex))
                {
                    LifecyclePlanner.PassPlan PreviousPass =
                        Output[PassIndex - 1];
                    if ((PreviousPass.Cut.Runs.Count > 0)
                        && TrySelectAdjacentFills(
                            Route.OrderedPasses[PassIndex - 1].FillCells,
                            Route.OrderedPasses[PassIndex].FillCells,
                            Grid,
                            BladeM,
                            PreviousPass.Cut.Runs[
                                PreviousPass.Cut.Runs.Count - 1].ExitPose,
                            GradeReturn,
                            out CoveragePlanner.PlanResult BacktrackedPreviousFill,
                            out RunSequencer.Result BacktrackedPreviousSequence,
                            out CoveragePlanner.PlanResult BacktrackedCurrentFill,
                            out RunSequencer.Result BacktrackedCurrentSequence))
                    {
                        Output[PassIndex - 1] =
                            new LifecyclePlanner.PassPlan(
                                PreviousPass.Cut,
                                BacktrackedPreviousSequence,
                                PreviousPass.CutOmittedCells,
                                BacktrackedPreviousFill.OmittedCells,
                                PreviousPass.CutShortOmittedCells,
                                BacktrackedPreviousFill.ShortRunOmittedCells);
                        FillPlans[PassIndex - 1] = BacktrackedPreviousFill;
                        FillPlans[PassIndex] = BacktrackedCurrentFill;
                        PreselectedFillSequences[PassIndex] = BacktrackedCurrentSequence;
                        Fill = BacktrackedCurrentFill;
                        FillSequence = BacktrackedCurrentSequence;
                        Current = GradeReturn
                            ? ReversePose(BacktrackedPreviousSequence.Runs[0].EntryPose)
                            : BacktrackedPreviousSequence.Runs[
                                BacktrackedPreviousSequence.Runs.Count - 1].ExitPose;
                    }
                }
                if (!PoseConnectsToSequence(Current.Value, FillSequence, Grid)
                    && (PassIndex > 0)
                    && (Output.Count == PassIndex))
                {
                    LifecyclePlanner.PassPlan PreviousPass =
                        Output[PassIndex - 1];
                    if ((PreviousPass.Cut.Runs.Count > 0)
                        && TryBacktrackPreviousFillAndCurrentPass(
                            Route.OrderedPasses[PassIndex - 1].FillCells,
                            Route.OrderedPasses[PassIndex].CutCells,
                            Route.OrderedPasses[PassIndex].FillCells,
                            Grid,
                            BladeM,
                            PreviousPass.Cut.Runs[
                                PreviousPass.Cut.Runs.Count - 1].ExitPose,
                            GradeReturn,
                            out CoveragePlanner.PlanResult TriplePreviousFill,
                            out RunSequencer.Result TriplePreviousSequence,
                            out CoveragePlanner.PlanResult TripleCut,
                            out RunSequencer.Result TripleCutSequence,
                            out CoveragePlanner.PlanResult TripleFill,
                            out RunSequencer.Result TripleFillSequence))
                    {
                        Output[PassIndex - 1] =
                            new LifecyclePlanner.PassPlan(
                                PreviousPass.Cut,
                                TriplePreviousSequence,
                                PreviousPass.CutOmittedCells,
                                TriplePreviousFill.OmittedCells,
                                PreviousPass.CutShortOmittedCells,
                                TriplePreviousFill.ShortRunOmittedCells);
                        FillPlans[PassIndex - 1] = TriplePreviousFill;
                        CutPlans[PassIndex] = TripleCut;
                        FillPlans[PassIndex] = TripleFill;
                        Cut = TripleCut;
                        CutSequence = TripleCutSequence;
                        Fill = TripleFill;
                        FillSequence = TripleFillSequence;
                        Current = GradeReturn
                            ? ReversePose(TriplePreviousSequence.Runs[0].EntryPose)
                            : TriplePreviousSequence.Runs[
                                TriplePreviousSequence.Runs.Count - 1].ExitPose;
                    }
                }
                if (!PoseConnectsToSequence(Current.Value, FillSequence, Grid)
                    && TryFillWithMinimalAdditionalEdgeOmission(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        Current.Value,
                        GradeReturn,
                        out CoveragePlanner.PlanResult TrimmedFill,
                        out RunSequencer.Result TrimmedFillSequence))
                {
                    Fill = TrimmedFill;
                    FillSequence = TrimmedFillSequence;
                }
            }
            ReportStage("fill_backtracking_and_omission");
            if (GradeReturn && FillSequence.Success && (FillSequence.Runs.Count > 1))
            {
                ConnectorPlanner.Pose? FillInbound =
                    CutSequence.Success && (CutSequence.Runs.Count > 0)
                        ? CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose
                        : Current;
                FillSequence = LifecyclePlanner.BuildContinuousFillSequence(
                    FillSequence,
                    FillInbound,
                    PlanningMinimumRadiusM,
                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                    Grid);
            }
            ReportStage("continuous_fill_compaction");
            if (!CutSequence.Success)
            {
                CutSequence = BuildFlexibleSequence(
                    Cut.Runs,
                    Grid,
                    CutSearchStart,
                    FillSequence.Success && (FillSequence.Runs.Count > 0)
                        ? FillSequence.Runs[0].EntryPose
                        : FillEntry);
            }
            if (!CutSequence.Success)
            {
                RunSequencer.Result UnanchoredCut =
                    BuildFlexibleSequence(Cut.Runs, Grid);
                if (UnanchoredCut.Success && (UnanchoredCut.Runs.Count > 0))
                {
                    RunSequencer.Result ConnectedFill =
                        BuildFlexibleSequence(
                            Fill.Runs,
                            Grid,
                            UnanchoredCut.Runs[
                                UnanchoredCut.Runs.Count - 1].ExitPose,
                            null);
                    if (ConnectedFill.Success
                        && SequencesConnect(UnanchoredCut, ConnectedFill, Grid))
                    {
                        CutSequence = UnanchoredCut;
                        FillSequence = ConnectedFill;
                    }
                }
            }
            if (FillSequence.Success
                && (FillSequence.Runs.Count > 0)
                && (!CutSequence.Success
                    || (CutSequence.Runs.Count == 0)
                    || !SequencesConnect(CutSequence, FillSequence, Grid))
                && TrySelectFeasibleCutCoverageCandidate(
                    Route.OrderedPasses[PassIndex].CutCells,
                    Grid,
                    BladeM,
                    CutSearchStart,
                    FillSequence,
                    out CoveragePlanner.PlanResult AlternativeCut,
                    out RunSequencer.Result AlternativeCutSequence))
            {
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan alternative_cut_coverage pass={0} heading={1:F1} runs={2} omitted_cells={3}",
                    PassIndex + 1,
                    AlternativeCut.HeadingDeg,
                    AlternativeCutSequence.Runs.Count,
                    AlternativeCut.OmittedCells.Count));
                Cut = AlternativeCut;
                CutSequence = AlternativeCutSequence;
            }
            ReportStage("alternative_cut_coverage_recovery");
            if (CutSequence.Success
                && (CutSequence.Runs.Count > 0)
                && (!FillSequence.Success
                    || (FillSequence.Runs.Count == 0)
                    || !SequencesConnect(CutSequence, FillSequence, Grid)))
            {
                FillSequence = BuildFlexibleSequence(
                    Fill.Runs,
                    Grid,
                    CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose,
                    null);
            }
            ReportStage("flexible_sequence_recovery");
            if (CutSequence.Success
                && (Fill.Runs.Count > 0)
                && (!FillSequence.Success
                    || (FillSequence.Runs.Count == 0)
                    || !SequencesConnect(CutSequence, FillSequence, Grid)))
            {
                ConnectorPlanner.Pose? AlternativeFillStart =
                    CutSequence.Runs.Count > 0
                        ? CutSequence.Runs[
                            CutSequence.Runs.Count - 1].ExitPose
                        : Current;
                if (AlternativeFillStart.HasValue
                    && TrySelectFeasibleFillCoverageCandidate(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        AlternativeFillStart.Value,
                        GradeReturn,
                        out CoveragePlanner.PlanResult AlternativeFill,
                        out RunSequencer.Result AlternativeFillSequence))
                {
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan alternative_fill_coverage pass={0} heading={1:F1} runs={2} omitted_cells={3}",
                        PassIndex + 1,
                        AlternativeFill.HeadingDeg,
                        AlternativeFillSequence.Runs.Count,
                        AlternativeFill.OmittedCells.Count));
                    Fill = AlternativeFill;
                    FillSequence = AlternativeFillSequence;
                }
            }
            ReportStage("alternative_fill_coverage_recovery");
            if (GradeReturn && FillSequence.Success && (FillSequence.Runs.Count > 1))
            {
                ConnectorPlanner.Pose? FillInbound =
                    CutSequence.Success && (CutSequence.Runs.Count > 0)
                        ? CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose
                        : Current;
                FillSequence = LifecyclePlanner.BuildContinuousFillSequence(
                    FillSequence,
                    FillInbound,
                    PlanningMinimumRadiusM,
                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                    Grid);
            }
            ReportStage("post_flexible_fill_compaction");
            if (GradeReturn
                && FillSequence.Success
                && (FillSequence.Runs.Count > 0)
                && !SupportsGradeReturn(
                    FillSequence,
                    Grid,
                    FillSequencePrepared: true))
            {
                ConnectorPlanner.Pose? GradeRecoveryStart =
                    CutSequence.Runs.Count > 0
                        ? CutSequence.Runs[
                            CutSequence.Runs.Count - 1].ExitPose
                        : Current;
                CoveragePlanner.PlanResult GradeFill = Fill;
                RunSequencer.Result GradeFillSequence =
                    FillSequence;
                Boolean GradeRecovered = GradeRecoveryStart.HasValue
                    && TrySelectFeasibleFillCoverageCandidate(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        GradeRecoveryStart.Value,
                        true,
                        out GradeFill,
                        out GradeFillSequence);
                if (GradeRecovered)
                {
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan alternative_grade_coverage pass={0} heading={1:F1} runs={2} omitted_cells={3}",
                        PassIndex + 1,
                        GradeFill.HeadingDeg,
                        GradeFillSequence.Runs.Count,
                        GradeFill.OmittedCells.Count));
                    Fill = GradeFill;
                    FillSequence = GradeFillSequence;
                }
                else
                {
                    RunSequencer.SequencedRun LastFill =
                        FillSequence.Runs[FillSequence.Runs.Count - 1];
                    ConnectorPlanner.Pose GradeEntry =
                        new ConnectorPlanner.Pose(
                            LastFill.Run.EndXy.X,
                            LastFill.Run.EndXy.Y,
                            LastFill.Run.HeadingDeg + Constants.DEGREES_PER_HALF_TURN);
                    TransitPlanner.Result GradeTurn =
                        TransitPlanner.Connect(
                            LastFill.ExitPose,
                            GradeEntry,
                            PlanningMinimumRadiusM,
                            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                            Grid,
                            EdgeAllowanceM: Grid.GridSizeM,
                            AllowForwardDetour: true);
                    FieldEdgePolicy GradeEdgePolicy =
                        new FieldEdgePolicy(
                            Grid, Grid.GridSizeM);
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan grade_turn_failure pass={0} fill_runs={1} work_end=({2:F2},{3:F2}) exit=({4:F2},{5:F2},{6:F1}) grade_entry_heading={7:F1} near_edge={8} reason={9}",
                        PassIndex + 1,
                        FillSequence.Runs.Count,
                        LastFill.Run.EndXy.X,
                        LastFill.Run.EndXy.Y,
                        LastFill.ExitPose.X,
                        LastFill.ExitPose.Y,
                        LastFill.ExitPose.HeadingDeg,
                        GradeEntry.HeadingDeg,
                        GradeEdgePolicy.IsFieldPointNearOuterEdge(
                            LastFill.Run.EndXy.X,
                            LastFill.Run.EndXy.Y),
                        GradeTurn.FailureReason));
                    FillSequence = new RunSequencer.Result(
                        false,
                        FillSequence.Runs,
                        FillSequence.Connectors,
                        FillSequence.ConnectorDistanceM,
                        FillSequence.MinimumLineupM,
                        "Final fill sequence cannot execute its required grade return.");
                }
            }
            ReportStage("final_grade_validation");
            List<IReadOnlyCollection<(Int32 Bx, Int32 By)>>
                InfeasibleCutRunCellSets =
                    new List<IReadOnlyCollection<(Int32, Int32)>>();
            if (Current.HasValue
                && FillSequence.Success
                && (FillSequence.Runs.Count > 0)
                && (!CutSequence.Success
                    || (CutSequence.Runs.Count == 0)
                    || !SequencesConnect(CutSequence, FillSequence, Grid)))
            {
                RunSequencer.Result DetourCutSequence =
                    RunSequencer.OptimizeFlexibleEndpoints(
                        Cut.Runs,
                        Current.Value,
                        FillSequence.Runs[0].EntryPose,
                        PlanningPreferredLineupM,
                        PlanningMinimumRadiusM,
                        Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                        Grid,
                        AllowForwardDetour: true);
                if (DetourCutSequence.Success
                    && PoseConnectsToSequence(
                        Current.Value, DetourCutSequence, Grid)
                    && SequencesConnect(
                        DetourCutSequence, FillSequence, Grid))
                {
                    CutSequence = DetourCutSequence;
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan infeasible_cut_forward_detour pass={0} runs={1} shortfall_m={2:F2}",
                        PassIndex + 1,
                        DetourCutSequence.Runs.Count,
                        DetourCutSequence.Runs.Sum(Run =>
                            Run.StartCoverageShortfallM
                                + Run.EndCoverageShortfallM)));
                }
                else
                {
                    foreach (Int32 RunIndex in
                        DetourCutSequence.InfeasibleRunIndices)
                    {
                        if ((RunIndex < 0) || (RunIndex >= Cut.Runs.Count))
                        {
                            continue;
                        }
                        InfeasibleCutRunCellSets.Add(Cut.Runs[RunIndex].Cells
                            .Select(Entry => Entry.Cell)
                            .Distinct()
                            .ToList());
                    }
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan infeasible_cut_forward_detour_failed pass={0} success={1} runs={2} start_connected={3} fill_connected={4} reason={5}",
                        PassIndex + 1,
                        DetourCutSequence.Success,
                        DetourCutSequence.Runs.Count,
                        DetourCutSequence.Success
                            && PoseConnectsToSequence(
                                Current.Value, DetourCutSequence, Grid),
                        DetourCutSequence.Success
                            && SequencesConnect(
                                DetourCutSequence, FillSequence, Grid),
                        DetourCutSequence.FailureReason));
                }
            }
            if (Current.HasValue
                && FillSequence.Success
                && (FillSequence.Runs.Count > 0)
                && (!CutSequence.Success
                    || (CutSequence.Runs.Count == 0)
                    || !SequencesConnect(CutSequence, FillSequence, Grid))
                && TryCutWithMinimalAdditionalEdgeOmission(
                    Route.OrderedPasses[PassIndex].CutCells,
                    Grid,
                    BladeM,
                    Current.Value,
                    Route.OrderedPasses[PassIndex].FillCells,
                    Fill,
                    FillSequence,
                    GradeReturn,
                    InfeasibleCutRunCellSets,
                    out CoveragePlanner.PlanResult RecoveredCut,
                    out RunSequencer.Result RecoveredCutSequence,
                    out CoveragePlanner.PlanResult RecoveredFill,
                    out RunSequencer.Result RecoveredFillSequence,
                    Diagnostic))
            {
                Cut = RecoveredCut;
                CutSequence = RecoveredCutSequence;
                CutPlans[PassIndex] = RecoveredCut;
                Fill = RecoveredFill;
                FillSequence = RecoveredFillSequence;
                FillPlans[PassIndex] = RecoveredFill;
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan infeasible_cut_edge_omission pass={0} heading={1:F1} runs={2} omitted_cells={3}",
                    PassIndex + 1,
                    RecoveredCut.HeadingDeg,
                    RecoveredCutSequence.Runs.Count,
                    RecoveredCut.OmittedCells.Count));
            }
            Boolean PreviousToFillConnected = !Current.HasValue
                || (CutSequence.Runs.Count > 0)
                || (FillSequence.Runs.Count == 0)
                || PoseConnectsToSequence(
                    Current.Value, FillSequence, Grid);
            Boolean PreviousToCutConnected = !Current.HasValue
                || (CutSequence.Runs.Count == 0)
                || PoseConnectsToSequence(
                    Current.Value, CutSequence, Grid);
            if (!PreviousToCutConnected
                && Current.HasValue
                && FillSequence.Success
                && (FillSequence.Runs.Count > 0)
                && TryCutWithMinimalAdditionalEdgeOmission(
                    Route.OrderedPasses[PassIndex].CutCells,
                    Grid,
                    BladeM,
                    Current.Value,
                    Route.OrderedPasses[PassIndex].FillCells,
                    Fill,
                    FillSequence,
                    GradeReturn,
                    Array.Empty<IReadOnlyCollection<(Int32 Bx, Int32 By)>>(),
                    out CoveragePlanner.PlanResult TrimmedCut,
                    out RunSequencer.Result TrimmedCutSequence,
                    out CoveragePlanner.PlanResult RecoveredInboundFill,
                    out RunSequencer.Result RecoveredInboundFillSequence,
                    Diagnostic))
            {
                Cut = TrimmedCut;
                CutSequence = TrimmedCutSequence;
                CutPlans[PassIndex] = TrimmedCut;
                Fill = RecoveredInboundFill;
                FillSequence = RecoveredInboundFillSequence;
                FillPlans[PassIndex] = RecoveredInboundFill;
                PreviousToCutConnected = true;
                PreviousToFillConnected = true;
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan inbound_cut_edge_omission pass={0} heading={1:F1} runs={2} omitted_cells={3}",
                    PassIndex + 1,
                    TrimmedCut.HeadingDeg,
                    TrimmedCutSequence.Runs.Count,
                    TrimmedCut.OmittedCells.Count));
            }
            if (!PreviousToCutConnected
                && (PassIndex > 0)
                && (Output.Count == PassIndex))
            {
                LifecyclePlanner.PassPlan PreviousPass =
                    Output[PassIndex - 1];
                if ((PreviousPass.Cut.Runs.Count > 0)
                    && TryBacktrackPreviousFillAndCurrentPass(
                        Route.OrderedPasses[PassIndex - 1].FillCells,
                        Route.OrderedPasses[PassIndex].CutCells,
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        PreviousPass.Cut.Runs[
                            PreviousPass.Cut.Runs.Count - 1].ExitPose,
                        GradeReturn,
                        out CoveragePlanner.PlanResult BacktrackedPreviousFill,
                        out RunSequencer.Result BacktrackedPreviousSequence,
                        out CoveragePlanner.PlanResult BacktrackedCut,
                        out RunSequencer.Result BacktrackedCutSequence,
                        out CoveragePlanner.PlanResult BacktrackedFill,
                        out RunSequencer.Result BacktrackedFillSequence,
                        Diagnostic))
                {
                    Output[PassIndex - 1] =
                        new LifecyclePlanner.PassPlan(
                            PreviousPass.Cut,
                            BacktrackedPreviousSequence,
                            PreviousPass.CutOmittedCells,
                            BacktrackedPreviousFill.OmittedCells,
                            PreviousPass.CutShortOmittedCells,
                            BacktrackedPreviousFill.ShortRunOmittedCells);
                    FillPlans[PassIndex - 1] = BacktrackedPreviousFill;
                    CutPlans[PassIndex] = BacktrackedCut;
                    FillPlans[PassIndex] = BacktrackedFill;
                    Cut = BacktrackedCut;
                    CutSequence = BacktrackedCutSequence;
                    Fill = BacktrackedFill;
                    FillSequence = BacktrackedFillSequence;
                    Current = GradeReturn
                        ? ReversePose(
                            BacktrackedPreviousSequence.Runs[0].EntryPose)
                        : BacktrackedPreviousSequence.Runs[
                            BacktrackedPreviousSequence.Runs.Count - 1].ExitPose;
                    PreviousToCutConnected = PoseConnectsToSequence(
                        Current.Value, CutSequence, Grid);
                    PreviousToFillConnected = (CutSequence.Runs.Count > 0)
                        || (FillSequence.Runs.Count == 0)
                        || PoseConnectsToSequence(
                            Current.Value, FillSequence, Grid);
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan inbound_cut_backtrack pass={0} previous_fill_heading={1:F1} cut_heading={2:F1} fill_heading={3:F1} omitted_cells={4}",
                        PassIndex + 1,
                        BacktrackedPreviousFill.HeadingDeg,
                        BacktrackedCut.HeadingDeg,
                        BacktrackedFill.HeadingDeg,
                        BacktrackedPreviousFill.OmittedCells.Count
                            + BacktrackedCut.OmittedCells.Count
                            + BacktrackedFill.OmittedCells.Count));
                }
            }
            if (!PreviousToCutConnected
                && (PassIndex > 0)
                && (Output.Count == PassIndex))
            {
                LifecyclePlanner.PassPlan PreviousPass =
                    Output[PassIndex - 1];
                ConnectorPlanner.Pose? PreviousIncoming =
                    (PassIndex > 1)
                        ? PassOutgoingPose(Output[PassIndex - 2], GradeReturn)
                        : null;
                if ((PreviousPass.Cut.Runs.Count > 0)
                    && TryBacktrackPreviousCutAndCurrentPass(
                        PreviousPass.Cut,
                        Route.OrderedPasses[PassIndex - 1].FillCells,
                        Route.OrderedPasses[PassIndex].CutCells,
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        PreviousIncoming,
                        PreviousPass.Cut.Runs[
                            PreviousPass.Cut.Runs.Count - 1].ExitPose,
                        GradeReturn,
                        out RunSequencer.Result DeeperPreviousCut,
                        out CoveragePlanner.PlanResult DeeperPreviousFill,
                        out RunSequencer.Result DeeperPreviousFillSequence,
                        out CoveragePlanner.PlanResult DeeperCut,
                        out RunSequencer.Result DeeperCutSequence,
                        out CoveragePlanner.PlanResult DeeperFill,
                        out RunSequencer.Result DeeperFillSequence,
                        Diagnostic))
                {
                    Output[PassIndex - 1] =
                        new LifecyclePlanner.PassPlan(
                            DeeperPreviousCut,
                            DeeperPreviousFillSequence,
                            PreviousPass.CutOmittedCells,
                            DeeperPreviousFill.OmittedCells,
                            PreviousPass.CutShortOmittedCells,
                            DeeperPreviousFill.ShortRunOmittedCells);
                    FillPlans[PassIndex - 1] = DeeperPreviousFill;
                    CutPlans[PassIndex] = DeeperCut;
                    FillPlans[PassIndex] = DeeperFill;
                    Cut = DeeperCut;
                    CutSequence = DeeperCutSequence;
                    Fill = DeeperFill;
                    FillSequence = DeeperFillSequence;
                    Current = GradeReturn
                        ? ReversePose(
                            DeeperPreviousFillSequence.Runs[0].EntryPose)
                        : DeeperPreviousFillSequence.Runs[
                            DeeperPreviousFillSequence.Runs.Count - 1].ExitPose;
                    PreviousToCutConnected = PoseConnectsToSequence(
                        Current.Value, CutSequence, Grid);
                    PreviousToFillConnected = (CutSequence.Runs.Count > 0)
                        || (FillSequence.Runs.Count == 0)
                        || PoseConnectsToSequence(
                            Current.Value, FillSequence, Grid);
                    RetainSelectedLifecycleConnections(
                        PreviousIncoming,
                        DeeperPreviousCut,
                        DeeperPreviousFillSequence,
                        GradeReturn,
                        Grid);
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan inbound_cut_deep_backtrack pass={0} previous_cut_runs={1} previous_fill_heading={2:F1} cut_heading={3:F1} fill_heading={4:F1} omitted_cells={5}",
                        PassIndex + 1,
                        DeeperPreviousCut.Runs.Count,
                        DeeperPreviousFill.HeadingDeg,
                        DeeperCut.HeadingDeg,
                        DeeperFill.HeadingDeg,
                        DeeperPreviousFill.OmittedCells.Count
                            + DeeperCut.OmittedCells.Count
                            + DeeperFill.OmittedCells.Count));
                }
            }
            if (GradeReturn
                && FillSequence.Success
                && (FillSequence.Runs.Count > 0)
                && !SupportsGradeReturn(
                    FillSequence,
                    Grid,
                    FillSequencePrepared: true))
            {
                ConnectorPlanner.Pose? LateGradeRecoveryStart =
                    CutSequence.Success && (CutSequence.Runs.Count > 0)
                        ? CutSequence.Runs[
                            CutSequence.Runs.Count - 1].ExitPose
                        : Current;
                if (LateGradeRecoveryStart.HasValue
                    && TrySelectFeasibleFillCoverageCandidate(
                        Route.OrderedPasses[PassIndex].FillCells,
                        Grid,
                        BladeM,
                        LateGradeRecoveryStart.Value,
                        true,
                        out CoveragePlanner.PlanResult LateGradeFill,
                        out RunSequencer.Result LateGradeFillSequence))
                {
                    RunSequencer.Result PreparedLateGradeFill =
                        LateGradeFillSequence.Runs.Count > 1
                            ? LifecyclePlanner.BuildContinuousFillSequence(
                                LateGradeFillSequence,
                                LateGradeRecoveryStart,
                                PlanningMinimumRadiusM,
                                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                                Grid)
                            : LateGradeFillSequence;
                    if (PreparedLateGradeFill.Success
                        && SupportsGradeReturn(
                            PreparedLateGradeFill,
                            Grid,
                            FillSequencePrepared: true)
                        && ((CutSequence.Runs.Count == 0)
                            || SequencesConnect(
                                CutSequence,
                                PreparedLateGradeFill,
                                Grid)))
                    {
                        Fill = LateGradeFill;
                        FillSequence = PreparedLateGradeFill;
                        FillPlans[PassIndex] = LateGradeFill;
                        RetainSelectedLifecycleConnections(
                            Current,
                            CutSequence,
                            FillSequence,
                            GradeReturn,
                            Grid);
                        Diagnostic?.Invoke(String.Format(
                            CultureInfo.InvariantCulture,
                            "whole_plan late_grade_recovery pass={0} heading={1:F1} runs={2} omitted_cells={3}",
                            PassIndex + 1,
                            LateGradeFill.HeadingDeg,
                            PreparedLateGradeFill.Runs.Count,
                            LateGradeFill.OmittedCells.Count));
                    }
                }
            }
            Boolean FinalGradeReturnValid = !GradeReturn
                || !FillSequence.Success
                || (FillSequence.Runs.Count == 0)
                || SupportsGradeReturn(
                    FillSequence,
                    Grid,
                    FillSequencePrepared: true);
            if (!CutSequence.Success
                || !FillSequence.Success
                || !FinalGradeReturnValid
                || !SequencesConnect(CutSequence, FillSequence, Grid)
                || !PreviousToCutConnected
                || !PreviousToFillConnected)
            {
                if (CutSequence.Success
                    && FillSequence.Success
                    && (!SequencesConnect(CutSequence, FillSequence, Grid)
                        || !PreviousToCutConnected
                        || !PreviousToFillConnected))
                {
                    CutSequence = new RunSequencer.Result(
                        false,
                        CutSequence.Runs,
                        CutSequence.Connectors,
                        CutSequence.ConnectorDistanceM,
                        CutSequence.MinimumLineupM,
                        "No complete incoming connector to the pass's first remaining work satisfies the edge policy.");
                }
                else if (!FinalGradeReturnValid)
                {
                    FillSequence = new RunSequencer.Result(
                        false,
                        FillSequence.Runs,
                        FillSequence.Connectors,
                        FillSequence.ConnectorDistanceM,
                        FillSequence.MinimumLineupM,
                        "Final fill sequence cannot execute its required grade return.");
                }
                Failures[PassIndex] = String.Format(
                    CultureInfo.InvariantCulture,
                        "whole_plan sequence_failure pass={0} cut_runs={1} fill_runs={2} cut_reason={3} fill_reason={4} cut_to_fill={5} previous_to_cut={6} previous_to_fill={7}",
                    PassIndex + 1,
                    Cut.Runs.Count,
                    Fill.Runs.Count,
                    CutSequence.FailureReason,
                    FillSequence.FailureReason,
                    SequencesConnect(CutSequence, FillSequence, Grid),
                    PreviousToCutConnected,
                    PreviousToFillConnected);
            }
            ReportStage("final_connectivity_validation");
            Boolean DeferredEntirePass = Failures[PassIndex] != null;
            if (DeferredEntirePass)
            {
                // Intent: scrap gating can leave an unconnectable remainder; defer
                // that cycle's dirt and keep the machine pose from the prior pass.
                FieldEdgePolicy FailedEdgePolicy =
                    new FieldEdgePolicy(Grid, Grid.GridSizeM);
                for (Int32 RunIndex = 0;
                    RunIndex < Cut.Runs.Count;
                    RunIndex += 1)
                {
                    CoveragePlanner.Run FailedRun = Cut.Runs[RunIndex];
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan failed_cut_run pass={0} run={1} cells={2} length_m={3:F2} heading={4:F1} start=({5:F2},{6:F2}) end=({7:F2},{8:F2})",
                        PassIndex + 1,
                        RunIndex,
                        FailedRun.Cells.Count,
                        FailedRun.LengthM,
                        FailedRun.HeadingDeg,
                        FailedRun.StartXy.X,
                        FailedRun.StartXy.Y,
                        FailedRun.EndXy.X,
                        FailedRun.EndXy.Y));
                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry
                        in FailedRun.Cells)
                    {
                        Boolean HasEdgeHeading =
                            FailedEdgePolicy.TryGetParallelHeadingDeg(
                                Entry.Cell,
                                out Double EdgeHeadingDeg);
                        Diagnostic?.Invoke(String.Format(
                            CultureInfo.InvariantCulture,
                            "whole_plan failed_cut_cell pass={0} run={1} cell=({2},{3}) edge={4} edge_heading={5}",
                            PassIndex + 1,
                            RunIndex,
                            Entry.Cell.Bx,
                            Entry.Cell.By,
                            FailedEdgePolicy.IsEdgeWorkCell(Entry.Cell),
                            HasEdgeHeading
                                ? EdgeHeadingDeg.ToString(
                                    "F1", CultureInfo.InvariantCulture)
                                : "none"));
                    }
                }
                for (Int32 RunIndex = 0;
                    RunIndex < Fill.Runs.Count;
                    RunIndex += 1)
                {
                    CoveragePlanner.Run FailedRun =
                        Fill.Runs[RunIndex];
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan failed_fill_run pass={0} run={1} cells={2} length_m={3:F2} heading={4:F1} start=({5:F2},{6:F2}) end=({7:F2},{8:F2})",
                        PassIndex + 1,
                        RunIndex,
                        FailedRun.Cells.Count,
                        FailedRun.LengthM,
                        FailedRun.HeadingDeg,
                        FailedRun.StartXy.X,
                        FailedRun.StartXy.Y,
                        FailedRun.EndXy.X,
                        FailedRun.EndXy.Y));
                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry
                        in FailedRun.Cells)
                    {
                        Boolean HasEdgeHeading =
                            FailedEdgePolicy.TryGetParallelHeadingDeg(
                                Entry.Cell,
                                out Double EdgeHeadingDeg);
                        Diagnostic?.Invoke(String.Format(
                            CultureInfo.InvariantCulture,
                            "whole_plan failed_fill_cell pass={0} run={1} cell=({2},{3}) edge={4} edge_heading={5}",
                            PassIndex + 1,
                            RunIndex,
                            Entry.Cell.Bx,
                            Entry.Cell.By,
                            FailedEdgePolicy.IsEdgeWorkCell(Entry.Cell),
                            HasEdgeHeading
                                ? EdgeHeadingDeg.ToString(
                                    "F1", CultureInfo.InvariantCulture)
                                : "none"));
                    }
                }
                Diagnostic?.Invoke(Failures[PassIndex]!);
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan deferred_unsequenceable_pass pass={0} cut_cells={1} fill_cells={2}",
                    PassIndex + 1,
                    Cut.OrderedCells.Count + Cut.ShortRunOmittedCells.Count,
                    Fill.OrderedCells.Count + Fill.ShortRunOmittedCells.Count));
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> DeferredCut =
                    new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(
                        Cut.ShortRunOmittedCells);
                DeferredCut.AddRange(Cut.OrderedCells);
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> DeferredFill =
                    new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(
                        Fill.ShortRunOmittedCells);
                DeferredFill.AddRange(Fill.OrderedCells);
                CutSequence = BuildSequence(
                    new List<CoveragePlanner.Run>(), Grid);
                FillSequence = BuildSequence(
                    new List<CoveragePlanner.Run>(), Grid);
                LifecyclePlanner.PassPlan DeferredPlan = new LifecyclePlanner.PassPlan(
                    CutSequence,
                    FillSequence,
                    Cut.OmittedCells,
                    Fill.OmittedCells,
                    DeferredCut,
                    DeferredFill,
                    DeferredEntirePass: true);
                DeferredPlan.FailureReason = Failures[PassIndex] ?? String.Empty;
                Output.Add(DeferredPlan);
                // Legacy StopOnFailure abort is replaced by end-of-job deferral.
            }
            else
            {
                if (CutSequence.Success && FillSequence.Success)
                {
                    RetainSelectedLifecycleConnections(
                        Current,
                        CutSequence,
                        FillSequence,
                        GradeReturn,
                        Grid);
                }
                Output.Add(new LifecyclePlanner.PassPlan(
                    CutSequence,
                    FillSequence,
                    Cut.OmittedCells,
                    Fill.OmittedCells,
                    Cut.ShortRunOmittedCells,
                    Fill.ShortRunOmittedCells));
            }
            Progress?.Invoke("sequencing", PassIndex + 1, PassCount);
            if ((PassTimer.Elapsed >= TimeSpan.FromSeconds(1.0))
                || DeferredEntirePass)
            {
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "whole_plan pass_timing pass={0} elapsed_s={1:F3} cut_runs={2} fill_runs={3} success={4}",
                    PassIndex + 1,
                    PassTimer.Elapsed.TotalSeconds,
                    Cut.Runs.Count,
                    Fill.Runs.Count,
                    !DeferredEntirePass));
            }
            Diagnostic?.Invoke(String.Format(
                CultureInfo.InvariantCulture,
                "whole_plan finalized_pass={0} cut_runs={1} fill_runs={2} cut_success={3} fill_success={4}",
                PassIndex + 1,
                CutSequence.Runs.Count,
                FillSequence.Runs.Count,
                CutSequence.Success,
                FillSequence.Success));
            if (!DeferredEntirePass
                && CutSequence.Success
                && FillSequence.Success
                && (CutSequence.Runs.Count > 0)
                && (FillSequence.Runs.Count > 0))
            {
                TransitPlanner.Result Link = TransitPlanner.Connect(
                    CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose,
                    FillSequence.Runs[0].EntryPose,
                    PlanningMinimumRadiusM,
                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                    Grid);
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "pass_link pass={0} success={1} mode={2} start=({3:F1},{4:F1},{5:F1}) end=({6:F1},{7:F1},{8:F1}) reason={9}",
                    PassIndex + 1,
                    Link.Success,
                    Link.Mode,
                    CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose.X,
                    CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose.Y,
                    CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose.HeadingDeg,
                    FillSequence.Runs[0].EntryPose.X,
                    FillSequence.Runs[0].EntryPose.Y,
                    FillSequence.Runs[0].EntryPose.HeadingDeg,
                    Link.FailureReason));
            }
            if (!DeferredEntirePass
                && CutSequence.Success
                && FillSequence.Success
                && (FillSequence.Runs.Count > 0))
            {
                RunSequencer.SequencedRun LastFill =
                    FillSequence.Runs[FillSequence.Runs.Count - 1];
                Current = LastFill.ExitPose;
                if (GradeReturn)
                {
                    List<RunSequencer.SequencedRun> GradeRuns =
                        LifecyclePlanner.BuildGradeRuns(
                            FillSequence.Runs,
                            PlanningPreferredLineupM,
                            PlanningMinimumRadiusM,
                            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                            Grid);
                    Current = GradeRuns[GradeRuns.Count - 1].ExitPose;
                }
            }
        }

        Int32 FailureCount = Failures.Count(Failure => Failure != null);
        Int32 ReportedFailures = 0;
        for (Int32 PassIndex = 0; PassIndex < PassCount; PassIndex += 1)
        {
            if ((Failures[PassIndex] != null) && (ReportedFailures < DIAGNOSTIC_ROUTE_LIMIT))
            {
                Diagnostic?.Invoke(Failures[PassIndex]!);
                ReportedFailures += 1;
            }
        }
        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "whole_plan sequence_failures={0} reported={1}",
            FailureCount,
            ReportedFailures));
        // The runs are final. The note is which piece each hop joins, and the price the cap used.
        NoteCutGaps(Route, Grid, Output);
        Int32 MarkedPieces = 0;
        Int32 StampedPieces = 0;
        foreach (Pass MarkedPass in Route.OrderedPasses)
        {
            if ((MarkedPass.CutPieceEnds != null) && (MarkedPass.CutPieceEnds.Count > 0))
            {
                MarkedPieces += 1;
            }

            if (MarkedPass.CutPieceStamp > 0)
            {
                StampedPieces += 1;
            }
            else
            {
                Diagnostic?.Invoke(String.Format(
                    CultureInfo.InvariantCulture,
                    "cut_piece_unmarked pass={0} stage={1} source={2} cells={3} ribbon={4}",
                    Route.OrderedPasses.IndexOf(MarkedPass) + 1,
                    MarkedPass.Stage,
                    MarkedPass.SoilSource,
                    MarkedPass.CutCells == null ? 0 : MarkedPass.CutCells.Count,
                    MarkedPass.RibbonOrder));
            }
        }

        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "cut_piece_marks at notes {0} of {1} stamped {2}",
            MarkedPieces,
            Route.OrderedPasses.Count,
            StampedPieces));
        RecordUnrecordedCells(Route, Grid, Output, Diagnostic);
        return Output;
    }

    /// <summary>
    /// Records every hop between consecutive cut runs.
    /// A hop is inter-piece when the runs belong to strips the planner chose separately.
    /// A hop inside one strip is intra-piece: the cells could not be cut in one run.
    /// </summary>
    /// <param name="Route">Route whose passes hold the piece marks.</param>
    /// <param name="Grid">Field grid. The price is measured on cell centres.</param>
    /// <param name="Output">Final cut sequences, index-aligned with the route.</param>
    private static void NoteCutGaps
        (
        Route Route,
        Grid Grid,
        List<LifecyclePlanner.PassPlan> Output
        )
    {
        Int32 Count = Math.Min(Route.OrderedPasses.Count, Output.Count);
        for (Int32 PassIndex = 0; PassIndex < Count; PassIndex += 1)
        {
            Pass Pass = Route.OrderedPasses[PassIndex];
            RunSequencer.Result Cut = Output[PassIndex].Cut;
            Pass.CutGapNotes = new List<Pass.CutGapNote>();
            if ((Cut == null) || (Cut.Runs == null) || (Cut.Runs.Count < 2))
            {
                continue;
            }

            Dictionary<(Int32 Bx, Int32 By, Int64 DepthBits), Queue<Int32>> Pieces =
                PieceQueues(Pass);
            Int32[] FirstPiece = new Int32[Cut.Runs.Count];
            Int32[] LastPiece = new Int32[Cut.Runs.Count];
            for (Int32 RunIndex = 0; RunIndex < Cut.Runs.Count; RunIndex += 1)
            {
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                    Cut.Runs[RunIndex].Run.Cells;
                // One cell is both ends. Taking it twice would read the next listing.
                FirstPiece[RunIndex] = PieceOf(Cells, Pieces, FromEnd: false);
                LastPiece[RunIndex] = (Cells == null) || (Cells.Count <= 1)
                    ? FirstPiece[RunIndex]
                    : PieceOf(Cells, Pieces, FromEnd: true);
            }

            for (Int32 RunIndex = 1; RunIndex < Cut.Runs.Count; RunIndex += 1)
            {
                RunSequencer.SequencedRun Previous = Cut.Runs[RunIndex - 1];
                RunSequencer.SequencedRun Next = Cut.Runs[RunIndex];
                Int32 PreviousPiece = LastPiece[RunIndex - 1];
                Int32 NextPiece = FirstPiece[RunIndex];
                Boolean Inter = (Pass.CutPieceEnds.Count > 1)
                    && (PreviousPiece >= 0)
                    && (NextPiece >= 0)
                    && (PreviousPiece != NextPiece);
                TransitPlanner.Result? Stored = null;
                if ((Cut.Connectors != null) && ((RunIndex - 1) < Cut.Connectors.Count))
                {
                    Stored = Cut.Connectors[RunIndex - 1];
                }

                // The note prices the hop these prepared runs will drive, not a second estimate.
                Double PricedM = LifecyclePlanner.MeasureCutHop(
                    Previous,
                    Next,
                    Stored,
                    PlanningMinimumRadiusM,
                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                    Grid).Metres;
                Boolean Showed = false;
                if (Pass.DecisionRunsRecorded
                    && (Next.Run.Cells != null)
                    && (Next.Run.Cells.Count > 0))
                {
                    (Int32 Bx, Int32 By) Start = Next.Run.Cells[0].Cell;
                    for (Int32 End = 0; End < Pass.DecisionRunEnds.Count; End += 1)
                    {
                        if ((Pass.DecisionRunEnds[End].Bx == Start.Bx)
                            && (Pass.DecisionRunEnds[End].By == Start.By))
                        {
                            Showed = true;
                            break;
                        }
                    }
                }

                Double LaterDepthM = 0.0;
                if (Next.Run.Cells != null)
                {
                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Next.Run.Cells)
                    {
                        LaterDepthM += Math.Abs(Entry.DepthM);
                    }
                }

                Pass.CutGapNotes.Add(new Pass.CutGapNote
                {
                    InterPiece = Inter,
                    PieceEnds = Pass.CutPieceEnds == null ? 0 : Pass.CutPieceEnds.Count,
                    PricedM = PricedM,
                    FromX = Previous.Run.EndXy.X,
                    FromY = Previous.Run.EndXy.Y,
                    ToX = Next.Run.StartXy.X,
                    ToY = Next.Run.StartXy.Y,
                    AssemblyStep = String.IsNullOrEmpty(Pass.CutAssemblyStep)
                        ? "unspecified"
                        : Pass.CutAssemblyStep,
                    PlanShowedRun = Showed,
                    PlanRecorded = Pass.DecisionRunsRecorded,
                    LaterRunBcy = LaterDepthM * Grid.AreaM2 * Constants.M3_TO_CY,
                });
            }
        }
    }

    /// <summary>
    /// Piece index of each cut cell, in the order the cells were listed.
    /// A repeated cell keeps a queue so each listing is used once.
    /// </summary>
    /// <param name="Pass">Haul whose cut pieces were marked.</param>
    /// <returns>Queues keyed by cell and depth bits. Empty when the cut was not marked.</returns>
    private static Dictionary<(Int32 Bx, Int32 By, Int64 DepthBits), Queue<Int32>> PieceQueues
        (
        Pass Pass
        )
    {
        Dictionary<(Int32 Bx, Int32 By, Int64 DepthBits), Queue<Int32>> Pieces =
            new Dictionary<(Int32 Bx, Int32 By, Int64 DepthBits), Queue<Int32>>();
        if ((Pass.CutPieceEnds == null) || (Pass.CutPieceEnds.Count == 0))
        {
            return Pieces;
        }

        Int32 Piece = 0;
        for (Int32 Index = 0; Index < Pass.CutCells.Count; Index += 1)
        {
            while ((Piece < Pass.CutPieceEnds.Count) && (Index >= Pass.CutPieceEnds[Piece]))
            {
                Piece += 1;
            }

            if (Piece >= Pass.CutPieceEnds.Count)
            {
                break;
            }

            ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Pass.CutCells[Index];
            (Int32 Bx, Int32 By, Int64 DepthBits) Key = (
                Entry.Cell.Bx,
                Entry.Cell.By,
                BitConverter.DoubleToInt64Bits(Entry.DepthM));
            if (!Pieces.TryGetValue(Key, out Queue<Int32>? Queue) || (Queue == null))
            {
                Queue = new Queue<Int32>();
                Pieces[Key] = Queue;
            }

            Queue.Enqueue(Piece);
        }

        return Pieces;
    }

    /// <summary>
    /// Piece index of the first or last cell of a run.
    /// </summary>
    /// <param name="Cells">Run cells in drive order.</param>
    /// <param name="Pieces">Piece queues built from the haul.</param>
    /// <param name="FromEnd">True reads the last cell. False reads the first.</param>
    /// <returns>The piece index, or -1 when the cell was not marked.</returns>
    private static Int32 PieceOf
        (
        IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Dictionary<(Int32 Bx, Int32 By, Int64 DepthBits), Queue<Int32>> Pieces,
        Boolean FromEnd
        )
    {
        if ((Cells == null) || (Cells.Count == 0) || (Pieces.Count == 0))
        {
            return -1;
        }

        ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = FromEnd
            ? Cells[Cells.Count - 1]
            : Cells[0];
        (Int32 Bx, Int32 By, Int64 DepthBits) Key = (
            Entry.Cell.Bx,
            Entry.Cell.By,
            BitConverter.DoubleToInt64Bits(Entry.DepthM));
        if (!Pieces.TryGetValue(Key, out Queue<Int32>? Queue)
            || (Queue == null)
            || (Queue.Count == 0))
        {
            return -1;
        }

        return Queue.Dequeue();
    }

    /// <summary>
    /// Depth below which a per-cell remainder counts as zero, in metres.
    /// </summary>
    private const Double UNRECORDED_DEPTH_TOLERANCE_M = 1e-12;

    /// <summary>
    /// Bank volume below which the driven cut and the driven fill of one pass
    /// count as equal, in BCY.
    /// </summary>
    private const Double DRIVEN_LOAD_TOLERANCE_BCY = 1e-6;

    /// <summary>
    /// Finds the depth that each final pass plan neither drives nor lists as
    /// deferred, stores it on the pass plan, and reports the totals.
    /// </summary>
    /// <param name="Route">Route whose passes hold the optimizer's allocation.</param>
    /// <param name="Grid">Field grid for the volume conversion.</param>
    /// <param name="Output">
    /// Final pass plans, index-aligned with the route. Each entry is replaced by
    /// a copy that carries its unrecorded cells.
    /// </param>
    /// <param name="Diagnostic">Optional diagnostic sink for the totals.</param>
    static private void RecordUnrecordedCells
        (
        Route Route,
        Grid Grid,
        List<LifecyclePlanner.PassPlan> Output,
        Action<String>? Diagnostic
        )
    {
        Double CutBcyPerDepthM = Grid.AreaM2 * Constants.M3_TO_CY;
        Double FillBcyPerDepthM = CutBcyPerDepthM * Grid.Compaction;
        Double UnrecordedCutBcy = 0.0;
        Double UnrecordedFillBcy = 0.0;
        Double GuidedCutBcy = 0.0;
        Double TwiceHandledCutBcy = 0.0;
        Double TwiceHandledFillBcy = 0.0;
        Int32 UnbalancedPasses = 0;
        // Intent: this runs after every backtracking rewrite, because sequencing
        // a later pass can replace the plan of an earlier one.
        for (Int32 PassIndex = 0; PassIndex < Output.Count; PassIndex += 1)
        {
            LifecyclePlanner.PassPlan Final = Output[PassIndex];
            Pass Allocation = Route.OrderedPasses[PassIndex];
            (List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Unrecorded,
                Double DrivenDepthM,
                Double TwiceHandledDepthM) Cut = SplitAllocatedDepth(
                    Allocation.CutCells,
                    Final.Cut,
                    Final.CutShortOmittedCells);
            (List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Unrecorded,
                Double DrivenDepthM,
                Double TwiceHandledDepthM) Fill = SplitAllocatedDepth(
                    Allocation.FillCells,
                    Final.Fill,
                    Final.FillShortOmittedCells);
            UnrecordedCutBcy += Cut.Unrecorded.Sum(Entry => Entry.DepthM) * CutBcyPerDepthM;
            UnrecordedFillBcy += Fill.Unrecorded.Sum(Entry => Entry.DepthM) * FillBcyPerDepthM;
            // Driven depth is the cut guidance actually puts on a blade-down run.
            GuidedCutBcy += Cut.DrivenDepthM * CutBcyPerDepthM;
            TwiceHandledCutBcy += Cut.TwiceHandledDepthM * CutBcyPerDepthM;
            TwiceHandledFillBcy += Fill.TwiceHandledDepthM * FillBcyPerDepthM;
            Double DrivenDifferenceBcy = (Cut.DrivenDepthM * CutBcyPerDepthM)
                - (Fill.DrivenDepthM * FillBcyPerDepthM);
            // A pass whose scraper load does not equal what it places.
            if (Math.Abs(DrivenDifferenceBcy) > DRIVEN_LOAD_TOLERANCE_BCY)
            {
                UnbalancedPasses += 1;
            }
            LifecyclePlanner.PassPlan Recorded = new LifecyclePlanner.PassPlan(
                Final.Cut,
                Final.Fill,
                Final.CutOmittedCells,
                Final.FillOmittedCells,
                Final.CutShortOmittedCells,
                Final.FillShortOmittedCells,
                Final.DeferredEntirePass,
                Cut.Unrecorded,
                Fill.Unrecorded);
            // The rebuild drops the reason unless it is copied onto the replacement.
            Recorded.FailureReason = Final.FailureReason;
            Output[PassIndex] = Recorded;
        }
        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "whole_plan unrecorded cut_bcy={0:F3} fill_bcy={1:F3} twice_handled_cut_bcy={2:F3} twice_handled_fill_bcy={3:F3} unbalanced_passes={4}",
            UnrecordedCutBcy,
            UnrecordedFillBcy,
            TwiceHandledCutBcy,
            TwiceHandledFillBcy,
            UnbalancedPasses));
        // Every whole_plan block adds, including a plan that speck settling later replaced.
        SmallLoadRules.AddWholePlanVolumes(UnrecordedCutBcy, UnrecordedFillBcy, GuidedCutBcy);
    }

    /// <summary>
    /// Records the cut the published pass plans drive, replacing the sum of every whole_plan block.
    /// </summary>
    /// <param name="Route">Route whose allocations match the plans.</param>
    /// <param name="Plans">Plans guidance is about to publish.</param>
    /// <param name="Grid">Field grid for the volume conversion.</param>
    private static void NoteFinalGuidedCut
        (
        Route Route,
        List<LifecyclePlanner.PassPlan> Plans,
        Grid Grid
        )
    {
        Double CutBcyPerDepthM = Grid.AreaM2 * Constants.M3_TO_CY;
        Double GuidedCutBcy = 0.0;
        Int32 Count = Math.Min(Route.OrderedPasses.Count, Plans.Count);
        for (Int32 PassIndex = 0; PassIndex < Count; PassIndex += 1)
        {
            Double DrivenDepthM = SplitAllocatedDepth(
                Route.OrderedPasses[PassIndex].CutCells,
                Plans[PassIndex].Cut,
                Plans[PassIndex].CutShortOmittedCells).DrivenDepthM;
            GuidedCutBcy += DrivenDepthM * CutBcyPerDepthM;
        }

        SmallLoadRules.SetGuidedCutBcy(GuidedCutBcy);
    }

    /// <summary>
    /// Splits the depth allocated to one side of one pass into driven, deferred,
    /// and left over.
    /// </summary>
    /// <param name="Allocated">Cells and depths the optimizer gave this side of the pass.</param>
    /// <param name="Sequence">Final sequence of this side; its runs are what guidance drives.</param>
    /// <param name="Deferred">Cells and depths the pass plan lists as deferred.</param>
    /// <returns>
    /// The depth per cell that is neither driven nor deferred, the total driven
    /// depth, and the total depth handled beyond the allocation (driven and also
    /// deferred), all in metres.
    /// </returns>
    static private (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Unrecorded,
        Double DrivenDepthM,
        Double TwiceHandledDepthM)
        SplitAllocatedDepth
        (
        IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Allocated,
        RunSequencer.Result Sequence,
        IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Deferred
        )
    {
        // Intent: work in depth per cell, not in sets of cells, so a cell that is
        // partly driven and partly deferred is accounted exactly.
        Dictionary<(Int32 Bx, Int32 By), Double> RemainingM =
            new Dictionary<(Int32 Bx, Int32 By), Double>();
        // First-seen order keeps the output list deterministic.
        List<(Int32 Bx, Int32 By)> CellOrder = new List<(Int32 Bx, Int32 By)>();
        foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Allocated)
        {
            AddDepth(RemainingM, CellOrder, Entry.Cell, Entry.DepthM);
        }
        Double DrivenDepthM = 0.0;
        foreach (RunSequencer.SequencedRun Item in Sequence.Runs)
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Item.Run.Cells)
            {
                DrivenDepthM += Entry.DepthM;
                AddDepth(RemainingM, CellOrder, Entry.Cell, -Entry.DepthM);
            }
        }
        foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Deferred)
        {
            AddDepth(RemainingM, CellOrder, Entry.Cell, -Entry.DepthM);
        }
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Unrecorded =
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
        Double TwiceHandledDepthM = 0.0;
        foreach ((Int32 Bx, Int32 By) Cell in CellOrder)
        {
            Double LeftM = RemainingM[Cell];
            if (LeftM > UNRECORDED_DEPTH_TOLERANCE_M)
            {
                Unrecorded.Add((Cell, LeftM));
            }
            else if (LeftM < -UNRECORDED_DEPTH_TOLERANCE_M)
            {
                // More depth handled than allocated: driven here and also deferred.
                TwiceHandledDepthM += -LeftM;
            }
        }
        return (Unrecorded, DrivenDepthM, TwiceHandledDepthM);
    }

    /// <summary>
    /// Adds a signed depth to one cell of a per-cell total.
    /// </summary>
    /// <param name="DepthByCell">Per-cell total, changed in place.</param>
    /// <param name="CellOrder">Cells in first-seen order, extended for a new cell.</param>
    /// <param name="Cell">Cell to change.</param>
    /// <param name="DepthM">Signed depth to add, in metres.</param>
    static private void AddDepth
        (
        Dictionary<(Int32 Bx, Int32 By), Double> DepthByCell,
        List<(Int32 Bx, Int32 By)> CellOrder,
        (Int32 Bx, Int32 By) Cell,
        Double DepthM
        )
    {
        if (!DepthByCell.TryGetValue(Cell, out Double Existing))
        {
            CellOrder.Add(Cell);
        }
        DepthByCell[Cell] = Existing + DepthM;
    }

    /// <summary>Checks fill, turnaround, and reverse grade connectivity for one pass.</summary>
    private static Boolean SupportsGradeReturn
        (
        RunSequencer.Result FillSequence,
        Grid Grid,
        Boolean FillSequencePrepared = false,
        Boolean RetainResults = false
        )
    {
        RunSequencer.Result Candidate = FillSequencePrepared
            ? FillSequence
            : LifecyclePlanner.BuildContinuousFillSequence(
                FillSequence,
                null,
                PlanningMinimumRadiusM,
                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                Grid);
        return LifecyclePlanner.SupportsPreparedGradeReturn(
            Candidate,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid,
            out _,
            RetainResults);
    }

    /// <summary>
    /// Protects only final selected pass connectors from speculative candidate-cache
    /// churn so lifecycle generation reuses the exact validated guidance.
    /// </summary>
    private static void RetainSelectedLifecycleConnections
        (
        ConnectorPlanner.Pose? Previous,
        RunSequencer.Result Cut,
        RunSequencer.Result Fill,
        Boolean GradeReturn,
        Grid Grid
        )
    {
        Double RadiusM = PlanningMinimumRadiusM;
        Double SampleM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
        ConnectorPlanner.Pose? First = Cut.Runs.Count > 0
            ? Cut.Runs[0].EntryPose
            : Fill.Runs.Count > 0
                ? Fill.Runs[0].EntryPose
                : null;
        if (Previous.HasValue && First.HasValue)
        {
            TransitPlanner.Connect(
                Previous.Value,
                First.Value,
                RadiusM,
                SampleM,
                Grid,
                EdgeAllowanceM: Grid.GridSizeM,
                AllowForwardDetour: true,
                RetainResult: true);
        }
        if ((Cut.Runs.Count > 0) && (Fill.Runs.Count > 0))
        {
            TransitPlanner.Connect(
                Cut.Runs[Cut.Runs.Count - 1].ExitPose,
                Fill.Runs[0].EntryPose,
                RadiusM,
                SampleM,
                Grid,
                EdgeAllowanceM: Grid.GridSizeM,
                AllowForwardDetour: true,
                RetainResult: true);
        }
        if (GradeReturn && (Fill.Runs.Count > 0))
        {
            SupportsGradeReturn(
                Fill,
                Grid,
                FillSequencePrepared: true,
                RetainResults: true);
        }
    }

    /// <summary>
    /// Keeps every heading candidate in the smallest available omission tier.
    /// </summary>
    private static List<CoveragePlanner.PlanResult> MinimalOmissionCandidates
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        (Double X, Double Y)? Start = null,
        (Double X, Double Y)? End = null
        )
    {
        List<CoveragePlanner.PlanResult> Candidates =
            OrderedCoverageCandidates(Cells, Grid, BladeM, Start, End);
        Int32 MinimumOmittedCells = Candidates.Min(
            Candidate => Candidate.OmittedCells.Count);
        return Candidates
            .Where(Candidate => Candidate.OmittedCells.Count == MinimumOmittedCells)
            .ToList();
    }

    /// <summary>
    /// Returns each distinct coverage geometry once, ordered first by omitted work
    /// and then by the planner's deterministic travel score. Opposite packing
    /// directions frequently produce the same unordered run set; the run sequencer
    /// can orient and reorder that geometry, so evaluating it twice adds no choices.
    /// </summary>
    private static List<CoveragePlanner.PlanResult> OrderedCoverageCandidates
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        (Double X, Double Y)? Start = null,
        (Double X, Double Y)? End = null
        )
    {
        return CoveragePlanner.CandidatePlans(
                Cells,
                Grid,
                BladeM,
                Start,
                End,
                PlanningMinimumWorkLengthM)
            .GroupBy(
                Candidate => CoverageGeometrySignature(Candidate),
                StringComparer.Ordinal)
            .Select(Group => Group
                .OrderBy(Candidate => Candidate.Score)
                .ThenBy(Candidate => Candidate.HeadingDeg)
                .First())
            .OrderBy(Candidate => Candidate.OmittedCells.Count)
            .ThenBy(Candidate => Candidate.Score)
            .ThenBy(Candidate => Candidate.HeadingDeg)
            .ToList();
    }

    /// <summary>
    /// Builds one strict production work sequence for lifecycle comparison.
    /// </summary>
    private static RunSequencer.Result BuildSequence
        (
        List<CoveragePlanner.Run> Runs,
        Grid Grid,
        ConnectorPlanner.Pose? Start = null,
        ConnectorPlanner.Pose? End = null
        )
    {
        return RunSequencer.Optimize(
            Runs,
            Start,
            End,
            PlanningPreferredLineupM,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
    }

    /// <summary>
    /// Sequences a flow ribbon without dropping the blade-down work.
    /// A strip the turning circle cannot enter is still driven along its centerline.
    /// </summary>
    /// <param name="Runs">Ribbon runs in drive order.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="Start">Pose the machine already holds, when one exists.</param>
    /// <returns>A successful sequence. Strip joins use the turning circle when it fits.</returns>
    private static RunSequencer.Result SequenceRibbon
        (
        List<CoveragePlanner.Run> Runs,
        Grid Grid,
        ConnectorPlanner.Pose? Start
        )
    {
        if (Runs.Count == 0)
        {
            return BuildSequence(Runs, Grid, Start, null);
        }

        // A run that credited no volume never had its ends computed. Do not sequence it.
        List<CoveragePlanner.Run> Credited = CoveragePlanner.WithCreditedVolume(Runs);
        if (Credited.Count == 0)
        {
            return BuildSequence(Credited, Grid, Start, null);
        }

        Double SpacingM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
        List<RunSequencer.SequencedRun> Prepared =
            new List<RunSequencer.SequencedRun>(Credited.Count);
        foreach (CoveragePlanner.Run Run in Credited)
        {
            Prepared.Add(PrepareRibbonRun(Run, SpacingM, Grid));
        }
        List<TransitPlanner.Result> Connectors = new List<TransitPlanner.Result>();
        Double ConnectorM = 0.0;
        for (Int32 Index = 1; Index < Prepared.Count; Index += 1)
        {
            TransitPlanner.Result Link = TransitPlanner.Connect(
                Prepared[Index - 1].ExitPose,
                Prepared[Index].EntryPose,
                PlanningMinimumRadiusM,
                SpacingM,
                Grid);
            if (!Link.Success)
            {
                // The turn does not fit. Keep the blade-down strips and
                // mark the join for the operator instead of deleting the pass.
                ConnectorPlanner.Pose From = Prepared[Index - 1].ExitPose;
                ConnectorPlanner.Pose To = Prepared[Index].EntryPose;
                Double Dx = To.X - From.X;
                Double Dy = To.Y - From.Y;
                Double LengthM = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>
                {
                    (From.X, From.Y),
                    (To.X, To.Y),
                };
                Link = new TransitPlanner.Result(
                    true,
                    true,
                    Points,
                    LengthM,
                    new List<TransitPlanner.Leg>
                    {
                        new TransitPlanner.Leg(true, Points),
                    },
                    LengthM,
                    "RIBBON_STRIP_JOIN",
                    "");
            }
            Connectors.Add(Link);
            ConnectorM += Link.LengthM;
        }
        // The lifecycle transit joins the previous pass to the first lineup.
        _ = Start;
        return new RunSequencer.Result(
            true,
            Prepared,
            Connectors,
            ConnectorM,
            0.0,
            "");
    }

    /// <summary>
    /// Shortest cut-to-cut hop this machine drives when one run reverses into the next.
    /// The lineups and the connector are the ones the lifecycle hop builder draws.
    /// </summary>
    /// <param name="Options">Machine length, turning diameter, and lineup mode for this run.</param>
    /// <returns>Hop length in metres, including both lineup straights.</returns>
    internal static Double MinimumTurnaroundM
        (
        HaulBuilderOptions Options
        )
    {
        using (SmallLoadRules.Push(Options))
        {
            // Open ground, so the field does not clip the straight the machine asked for.
            Grid Field = OpenTurnaroundField();
            Double LineupM = SmallLoadRules.EquipmentLengthM;
            Double SpacingM = Math.Min(Constants.HALF_SCALE, Field.GridSizeM);
            (Double X, Double Y) Meet = (
                Field.MinX + (Field.Width * Field.GridSizeM * Constants.HALF_SCALE),
                Field.MinY + (Field.Height * Field.GridSizeM * Constants.HALF_SCALE));
            CoveragePlanner.Run Leaving = new CoveragePlanner.Run(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                (Meet.X, Meet.Y - 20.0),
                Meet,
                0.0,
                0.0);
            // The next run starts where the first ended and heads back the way it came.
            CoveragePlanner.Run Entering = new CoveragePlanner.Run(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                Meet,
                (Meet.X, Meet.Y - 20.0),
                180.0,
                0.0);
            RunSequencer.SequencedRun Previous = PrepareCutRun(Leaving, SpacingM, Field, LineupM);
            RunSequencer.SequencedRun Next = PrepareCutRun(Entering, SpacingM, Field, LineupM);
            return LifecyclePlanner.MeasureCutHop(
                Previous,
                Next,
                null,
                SmallLoadRules.TurningRadiusM,
                SpacingM,
                Field).Metres;
        }
    }

    /// <summary>
    /// Flat open field large enough for an equipment-length lineup and one turning circle.
    /// </summary>
    /// <returns>A 160 m square of valid cells.</returns>
    private static Grid OpenTurnaroundField
        (
        )
    {
        const Int32 Size = 160;
        Boolean[,] Valid = new Boolean[Size, Size];
        Double[,] Existing = new Double[Size, Size];
        Double[,] Target = new Double[Size, Size];
        for (Int32 By = 0; By < Size; By += 1)
        {
            for (Int32 Bx = 0; Bx < Size; Bx += 1)
            {
                Valid[By, Bx] = true;
            }
        }

        return new Grid(
            1.0,
            Size,
            Size,
            0.0,
            0.0,
            12,
            true,
            0.0,
            0.0,
            Existing,
            Target,
            Valid,
            1.0,
            1.0,
            0.0,
            new List<List<(Double X, Double Y)>>());
    }

    /// <summary>
    /// Lineup for one ribbon strip. Entry and exit headings follow the curve,
    /// so a strip that bends does not arrive at the fill facing backwards.
    /// </summary>
    /// <param name="Run">Ribbon run.</param>
    /// <param name="SpacingM">Lineup sample step.</param>
    /// <param name="Grid">Field grid.</param>
    /// <returns>Prepared run whose poses match the centerline ends.</returns>
    private static RunSequencer.SequencedRun PrepareRibbonRun
        (
        CoveragePlanner.Run Run,
        Double SpacingM,
        Grid Grid
        )
    {
        // Guidance is active here, so the lineup is the one this build was given.
        return PrepareCutRun(Run, SpacingM, Grid, PlanningPreferredLineupM);
    }

    /// <summary>
    /// Lineup for one cut run, using an explicit preferred straight.
    /// The growth-time cap calls this with the same equipment length guidance uses,
    /// so the priced hop is the hop the lifecycle will draw.
    /// </summary>
    /// <param name="Run">Cut run.</param>
    /// <param name="SpacingM">Lineup sample step.</param>
    /// <param name="Grid">Field grid.</param>
    /// <param name="PreferredLineupM">Straight wanted at each end before the field clips it.</param>
    /// <returns>Prepared run whose poses match the centerline ends.</returns>
    internal static RunSequencer.SequencedRun PrepareCutRun
        (
        CoveragePlanner.Run Run,
        Double SpacingM,
        Grid Grid,
        Double PreferredLineupM
        )
    {
        IReadOnlyList<(Double X, Double Y)> Points =
            (Run.DrivePoints != null) && (Run.DrivePoints.Count >= 2)
                ? Run.DrivePoints
                : new List<(Double X, Double Y)> { Run.StartXy, Run.EndXy };
        Double EntryHeadingDeg = RibbonHeading(Points[0], Points[1], Run.HeadingDeg);
        (Double X, Double Y) Last = Points[Points.Count - 1];
        (Double X, Double Y) Before = Points[Points.Count - 2];
        Double ExitHeadingDeg = RibbonHeading(Before, Last, Run.HeadingDeg);
        // The configured length is the most this run will draw. A caller that asks for less keeps the shorter request.
        Double EntryPreferredM = PreferredLineupM;
        Double ExitPreferredM = PreferredLineupM;
        if (SmallLoadRules.IsActive)
        {
            EntryPreferredM = Math.Min(PreferredLineupM, SmallLoadRules.EntryLineupM);
            ExitPreferredM = Math.Min(PreferredLineupM, SmallLoadRules.ExitStraightM);
        }

        Double EntryM = LineupRoom(
            Points[0],
            EntryHeadingDeg + Constants.DEGREES_PER_HALF_TURN,
            EntryPreferredM,
            SpacingM,
            Grid);
        Double ExitM = LineupRoom(
            Last,
            ExitHeadingDeg,
            ExitPreferredM,
            SpacingM,
            Grid);
        Double EntryRad = EntryHeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
        Double ExitRad = ExitHeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
        ConnectorPlanner.Pose Entry = new ConnectorPlanner.Pose(
            Points[0].X - (Math.Sin(EntryRad) * EntryM),
            Points[0].Y - (Math.Cos(EntryRad) * EntryM),
            EntryHeadingDeg);
        ConnectorPlanner.Pose Exit = new ConnectorPlanner.Pose(
            Last.X + (Math.Sin(ExitRad) * ExitM),
            Last.Y + (Math.Cos(ExitRad) * ExitM),
            ExitHeadingDeg);
        // A pose off the field is not a driven end. Sampling it builds a connector of kilometres.
        RequireOnFieldPose(Run, Entry, "entry", Grid);
        RequireOnFieldPose(Run, Exit, "exit", Grid);
        return new RunSequencer.SequencedRun(
            Run,
            Entry,
            Exit,
            EntryM,
            ExitM,
            0.0,
            0.0);
    }

    /// <summary>
    /// Refuses a lineup pose that is not finite or not on the field.
    /// The exception names the run so a bad end fails before a connector is sampled.
    /// </summary>
    /// <param name="Run">Run the pose was built from.</param>
    /// <param name="Pose">Entry or exit pose about to be sequenced.</param>
    /// <param name="Which">"entry" or "exit".</param>
    /// <param name="Grid">Field the pose must lie on.</param>
    private static void RequireOnFieldPose
        (
        CoveragePlanner.Run Run,
        ConnectorPlanner.Pose Pose,
        String Which,
        Grid Grid
        )
    {
        Boolean Finite = Double.IsFinite(Pose.X)
            && Double.IsFinite(Pose.Y)
            && Double.IsFinite(Pose.HeadingDeg);
        // A lane that only grazes the edge is still a lane. One that is nowhere near the field is a bug.
        Double Near = Grid.GridSizeM * 12.0;
        if (Finite
            && (Pose.X >= Grid.MinX - Near) && (Pose.X <= Grid.MinX + (Grid.Width * Grid.GridSizeM) + Near)
            && (Pose.Y >= Grid.MinY - Near) && (Pose.Y <= Grid.MinY + (Grid.Height * Grid.GridSizeM) + Near))
        {
            return;
        }

        Double CreditedM = 0.0;
        Int32 Cells = (Run.Cells == null) ? 0 : Run.Cells.Count;
        if (Run.Cells != null)
        {
            for (Int32 Index = 0; Index < Run.Cells.Count; Index += 1)
            {
                Double DepthM = Run.Cells[Index].DepthM;
                if (Double.IsFinite(DepthM) && (DepthM > 0.0))
                {
                    CreditedM += DepthM;
                }
            }
        }

        String First = Cells == 0
            ? "(none)"
            : String.Format(
                CultureInfo.InvariantCulture,
                "({0},{1})",
                Run.Cells[0].Cell.Bx,
                Run.Cells[0].Cell.By);
        throw new InvalidOperationException(String.Format(
            CultureInfo.InvariantCulture,
            "Coverage run {0} pose is not finite or not on the field. cells={1} creditedDepthM={2:G17} headingDeg={3:G17} lengthM={4:G17} start=({5:G17},{6:G17}) end=({7:G17},{8:G17}) firstCell={9} pose=({10:G17},{11:G17}) heading={12:G17}",
            Which,
            Cells,
            CreditedM,
            Run.HeadingDeg,
            Run.LengthM,
            Run.StartXy.X,
            Run.StartXy.Y,
            Run.EndXy.X,
            Run.EndXy.Y,
            First,
            Pose.X,
            Pose.Y,
            Pose.HeadingDeg));
    }

    /// <summary>Compass heading of a centerline step.</summary>
    /// <param name="From">Step start.</param>
    /// <param name="To">Step end.</param>
    /// <param name="FallbackDeg">Heading used when the step has no length.</param>
    /// <returns>Heading in degrees, 0 at north.</returns>
    private static Double RibbonHeading
        (
        (Double X, Double Y) From,
        (Double X, Double Y) To,
        Double FallbackDeg
        )
    {
        Double Dx = To.X - From.X;
        Double Dy = To.Y - From.Y;
        if (((Dx * Dx) + (Dy * Dy)) <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
        {
            return FallbackDeg;
        }
        return (Math.Atan2(Dx, Dy) * Constants.DEGREES_PER_HALF_TURN / Math.PI
            + Constants.DEGREES_PER_TURN) % Constants.DEGREES_PER_TURN;
    }

    /// <summary>Straight distance available inside the field along a heading.</summary>
    /// <param name="Origin">Lineup start.</param>
    /// <param name="HeadingDeg">Direction to measure.</param>
    /// <param name="PreferredM">Longest lineup wanted.</param>
    /// <param name="SpacingM">Sample step.</param>
    /// <param name="Grid">Field grid.</param>
    /// <returns>Metres that stay on the field, up to the preferred lineup.</returns>
    private static Double LineupRoom
        (
        (Double X, Double Y) Origin,
        Double HeadingDeg,
        Double PreferredM,
        Double SpacingM,
        Grid Grid
        )
    {
        Double Radians = HeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
        Double UnitX = Math.Sin(Radians);
        Double UnitY = Math.Cos(Radians);
        Double RoomM = 0.0;
        Double StepM = Math.Max(SpacingM, Grid.GridSizeM * 0.25);
        while ((RoomM + StepM) <= PreferredM + Constants.NUMERIC_COMPARISON_TOLERANCE)
        {
            Double NextM = Math.Min(PreferredM, RoomM + StepM);
            if (!Grid.ContainsWorldXy(
                Origin.X + (UnitX * NextM),
                Origin.Y + (UnitY * NextM)))
            {
                break;
            }
            RoomM = NextM;
            if (NextM >= PreferredM - Constants.NUMERIC_COMPARISON_TOLERANCE) break;
        }
        return RoomM;
    }

    /// <summary>
    /// Points the cut exit and the fill entry along the haul between them.
    /// A lineup that runs past the fill makes the turning circle face backwards.
    /// </summary>
    /// <param name="Cut">Sequenced cut ribbon.</param>
    /// <param name="Fill">Sequenced fill ribbon.</param>
    private static void AimRibbonHaul
        (
        RunSequencer.Result Cut,
        RunSequencer.Result Fill
        )
    {
        if ((Cut.Runs.Count == 0) || (Fill.Runs.Count == 0)) return;
        RunSequencer.SequencedRun CutRun = Cut.Runs[Cut.Runs.Count - 1];
        RunSequencer.SequencedRun FillRun = Fill.Runs[0];
        Double BearingDeg = RibbonHeading(
            CutRun.Run.EndXy,
            FillRun.Run.StartXy,
            CutRun.ExitPose.HeadingDeg);
        Cut.Runs[Cut.Runs.Count - 1] = new RunSequencer.SequencedRun(
            CutRun.Run,
            CutRun.EntryPose,
            new ConnectorPlanner.Pose(CutRun.Run.EndXy.X, CutRun.Run.EndXy.Y, BearingDeg),
            CutRun.EntryLineupM,
            0.0,
            CutRun.StartCoverageShortfallM,
            0.0);
        Fill.Runs[0] = new RunSequencer.SequencedRun(
            FillRun.Run,
            new ConnectorPlanner.Pose(FillRun.Run.StartXy.X, FillRun.Run.StartXy.Y, BearingDeg),
            FillRun.ExitPose,
            0.0,
            FillRun.ExitLineupM,
            0.0,
            FillRun.EndCoverageShortfallM);
    }

    /// <summary>Builds a bounded flexible-endpoint sequence after strict ordering fails.</summary>
    private static RunSequencer.Result BuildFlexibleSequence
        (
        List<CoveragePlanner.Run> Runs,
        Grid Grid,
        ConnectorPlanner.Pose? Start = null,
        ConnectorPlanner.Pose? End = null
        )
    {
        return RunSequencer.OptimizeFlexibleEndpoints(
            Runs,
            Start,
            End,
            PlanningPreferredLineupM,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
    }

    /// <summary>
    /// Compares both complete fill bearings using the actual post-grade exit.
    /// Reverse grading finishes at the fill's entry end, so an ordinary sequence
    /// end anchor scores the wrong route boundary when grade return is enabled.
    /// The lower driven-metre score wins. Manual assists break ties only, because
    /// their length is already inside that score. Equal scores keep the earlier seed.
    /// </summary>
    static internal RunSequencer.Result SelectGradeAwareFillDirection
        (
        List<CoveragePlanner.Run> Runs,
        RunSequencer.Result Existing,
        Grid Grid,
        ConnectorPlanner.Pose CutExit,
        ConnectorPlanner.Pose? NextWorkEntry,
        out Double BaselineScoreM,
        out Double SelectedScoreM,
        out Int32 CandidatesEvaluated
        )
    {
        if (Runs == null) throw new ArgumentNullException(nameof(Runs));
        if (Existing == null) throw new ArgumentNullException(nameof(Existing));
        if (Grid == null) throw new ArgumentNullException(nameof(Grid));
        BaselineScoreM = Double.PositiveInfinity;
        SelectedScoreM = Double.PositiveInfinity;
        CandidatesEvaluated = 0;
        if (!Existing.Success || (Runs.Count == 0)) return Existing;

        List<RunSequencer.Result> Seeds = new List<RunSequencer.Result>
        {
            Existing,
            LifecyclePlanner.ReversePreparedSequence(Existing),
            BuildSequence(Runs, Grid, CutExit, null),
        };
        if (NextWorkEntry.HasValue)
        {
            // Reversing a forward connector from the post-grade exit to the
            // next work pose produces a connector from the reversed next-work
            // pose to the fill entry.  This anchor exposes the other bearing
            // without weakening any connector rule.
            Seeds.Add(BuildSequence(
                Runs,
                Grid,
                ReversePose(NextWorkEntry.Value),
                null));
        }

        RunSequencer.Result Best = Existing;
        Int32 BestManualAssists = Int32.MaxValue;
        HashSet<String> Seen = new HashSet<String>(StringComparer.Ordinal);
        for (Int32 SeedIndex = 0; SeedIndex < Seeds.Count; SeedIndex += 1)
        {
            RunSequencer.Result Seed = Seeds[SeedIndex];
            if (!Seed.Success || (Seed.Runs.Count == 0)) continue;
            RunSequencer.Result Prepared =
                LifecyclePlanner.BuildContinuousFillSequence(
                    Seed,
                    CutExit,
                    PlanningMinimumRadiusM,
                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                    Grid);
            if (!Prepared.Success || (Prepared.Runs.Count == 0)) continue;
            String Key = SequenceDirectionSignature(Prepared);
            if (!Seen.Add(Key)) continue;
            if (!TryScoreGradeAwareFillDirection(
                Prepared,
                Grid,
                CutExit,
                NextWorkEntry,
                out Double ScoreM,
                out Int32 ManualAssists))
            {
                continue;
            }
            CandidatesEvaluated += 1;
            if (SeedIndex == 0) BaselineScoreM = ScoreM;
            // Task B's shorter-metres rule saved 362 m on TheShop2, under the
            // noise threshold, so the assist-first comparison stays.
            if ((ManualAssists > BestManualAssists)
                || ((ManualAssists == BestManualAssists)
                    && (ScoreM >= (SelectedScoreM - Constants.NUMERIC_COMPARISON_TOLERANCE))))
            {
                continue;
            }
            Best = Prepared;
            BestManualAssists = ManualAssists;
            SelectedScoreM = ScoreM;
        }
        if (!Double.IsFinite(SelectedScoreM)
            && Double.IsFinite(BaselineScoreM))
        {
            SelectedScoreM = BaselineScoreM;
        }
        return Best;
    }

    /// <summary>
    /// Reports whether a fill bearing should replace the current selection.
    /// </summary>
    /// <param name="ScoreM">Driven metres of the candidate bearing.</param>
    /// <param name="ManualAssists">Manual assists of the candidate bearing.</param>
    /// <param name="SelectedScoreM">Driven metres of the bearing kept so far.</param>
    /// <param name="BestManualAssists">Manual assists of the bearing kept so far.</param>
    /// <returns>
    /// True when the candidate has fewer driven metres, or the same metres and
    /// fewer manual assists.
    /// </returns>
    static internal Boolean PrefersGradeAwareCandidate
        (
        Double ScoreM,
        Int32 ManualAssists,
        Double SelectedScoreM,
        Int32 BestManualAssists
        )
    {
        // Assist length is already inside ScoreM, so assists only break a tie.
        if (ScoreM < (SelectedScoreM - Constants.NUMERIC_COMPARISON_TOLERANCE))
        {
            return true;
        }
        if (Math.Abs(ScoreM - SelectedScoreM) > Constants.NUMERIC_COMPARISON_TOLERANCE)
        {
            return false;
        }
        return ManualAssists < BestManualAssists;
    }

    /// <summary>Scores the true cut-to-fill-to-grade-to-next-work boundary.</summary>
    private static Boolean TryScoreGradeAwareFillDirection
        (
        RunSequencer.Result Fill,
        Grid Grid,
        ConnectorPlanner.Pose CutExit,
        ConnectorPlanner.Pose? NextWorkEntry,
        out Double ScoreM,
        out Int32 ManualAssists
        )
    {
        ScoreM = Double.PositiveInfinity;
        ManualAssists = Int32.MaxValue;
        if (!LifecyclePlanner.SupportsPreparedGradeReturn(
            Fill,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid,
            out _))
        {
            return false;
        }
        TransitPlanner.Result Inbound = TransitPlanner.Connect(
            CutExit,
            Fill.Runs[0].EntryPose,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid,
            EdgeAllowanceM: Grid.GridSizeM,
            AllowForwardDetour: true);
        if (!Inbound.Success) return false;
        List<RunSequencer.SequencedRun> GradeRuns =
            LifecyclePlanner.BuildGradeRuns(
                Fill.Runs,
                PlanningPreferredLineupM,
                PlanningMinimumRadiusM,
                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                Grid);
        TransitPlanner.Result TurnToGrade = TransitPlanner.Connect(
            Fill.Runs[Fill.Runs.Count - 1].ExitPose,
            GradeRuns[0].EntryPose,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid,
            EdgeAllowanceM: Grid.GridSizeM,
            AllowForwardDetour: true);
        if (!TurnToGrade.Success) return false;
        TransitPlanner.Result? Outbound = null;
        if (NextWorkEntry.HasValue)
        {
            Outbound = TransitPlanner.Connect(
                GradeRuns[GradeRuns.Count - 1].ExitPose,
                NextWorkEntry.Value,
                PlanningMinimumRadiusM,
                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                Grid,
                EdgeAllowanceM: Grid.GridSizeM,
                AllowForwardDetour: true);
            if (!Outbound.Success) return false;
        }
        ScoreM = Inbound.LengthM
            + TurnToGrade.LengthM
            + (2.0 * Fill.ConnectorDistanceM)
            + (Outbound?.LengthM ?? 0.0);
        ManualAssists = ConnectorManualAssistCount(Inbound)
            + ConnectorManualAssistCount(TurnToGrade)
            + (Outbound == null ? 0 : ConnectorManualAssistCount(Outbound))
            + (2 * Fill.Connectors.Sum(ConnectorManualAssistCount));
        return true;
    }

    /// <summary>Returns a deterministic signature for a prepared drive direction.</summary>
    private static String SequenceDirectionSignature
        (
        RunSequencer.Result Sequence
        ) => String.Join(
            ";",
            Sequence.Runs.Select(Run => String.Format(
                CultureInfo.InvariantCulture,
                "{0:F2},{1:F2}>{2:F2},{3:F2}@{4:F1}",
                Run.Run.StartXy.X,
                Run.Run.StartXy.Y,
                Run.Run.EndXy.X,
                Run.Run.EndXy.Y,
                Run.Run.HeadingDeg)));

    /// <summary>Counts explicit operator-alignment legs in one connector.</summary>
    private static Int32 ConnectorManualAssistCount
        (
        TransitPlanner.Result Connector
        ) => Connector.Legs.Count(Leg => Leg.OperatorAlignmentRequired);

    /// <summary>
    /// Preserves a compact cut layout by trying bounded endpoint recovery before
    /// the coverage search falls through to a more fragmented heading. Flexible
    /// endpoint distance remains explicit coverage shortfall and the lifecycle
    /// performs it blade-down on the adjoining connector.
    /// </summary>
    static internal RunSequencer.Result BuildCutSequenceWithEndpointRecovery
        (
        List<CoveragePlanner.Run> Runs,
        Grid Grid,
        ConnectorPlanner.Pose? Start = null,
        ConnectorPlanner.Pose? End = null
        )
    {
        RunSequencer.Result Strict = BuildSequence(Runs, Grid, Start, End);
        if (Strict.Success) return Strict;
        RunSequencer.Result Recovered =
            BuildFlexibleSequence(Runs, Grid, Start, End);
        if (!Recovered.Success || (Recovered.Runs.Count == 0))
        {
            return Recovered;
        }
        // Internal shortfalls are worked blade-down by AppendSequenceConnector.
        // A shortfall at the outer ends has no adjoining work connector and would
        // therefore change the completed cut surface, so reject it transactionally.
        if ((Recovered.Runs[0].StartCoverageShortfallM > Constants.NUMERIC_COMPARISON_TOLERANCE)
            || (Recovered.Runs[Recovered.Runs.Count - 1]
                .EndCoverageShortfallM > Constants.NUMERIC_COMPARISON_TOLERANCE))
        {
            return new RunSequencer.Result(
                false,
                Recovered.Runs,
                Recovered.Connectors,
                Recovered.ConnectorDistanceM,
                Recovered.MinimumLineupM,
                "Compact cut recovery would leave an external coverage shortfall.");
        }
        return Recovered;
    }

    /// <summary>
    /// Tries every bounded coverage heading in omission-count/score order after
    /// the minimum-omission geometry proves impossible to sequence. This lets a
    /// compact edge-parallel plan omit the smallest incompatible corner set
    /// instead of retaining multiple short runs with no forward exit.
    /// </summary>
    private static Boolean TrySelectFeasibleFillCoverageCandidate
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose Start,
        Boolean GradeReturn,
        out CoveragePlanner.PlanResult SelectedPlan,
        out RunSequencer.Result SelectedSequence
        )
    {
        List<CoveragePlanner.PlanResult> Candidates =
            CoveragePlanner.CandidatePlans(
                Cells,
                Grid,
                BladeM,
                (Start.X, Start.Y),
                null)
            .GroupBy(
                Candidate => CoverageGeometrySignature(Candidate),
                StringComparer.Ordinal)
            .Select(Group => Group
                .OrderBy(Candidate => Candidate.Score)
                .ThenBy(Candidate => Candidate.HeadingDeg)
                .First())
            .OrderBy(Candidate => Candidate.OmittedCells.Count)
            .ThenBy(Candidate => Candidate.Score)
            .ThenBy(Candidate => Candidate.HeadingDeg)
            .ToList();
        foreach (CoveragePlanner.PlanResult Candidate in Candidates)
        {
            if (TryBuildFeasibleFillCandidate(
                Candidate,
                Grid,
                Start,
                GradeReturn,
                out RunSequencer.Result Sequence))
            {
                SelectedPlan = Candidate;
                SelectedSequence = Sequence;
                return true;
            }
        }
        SelectedPlan = PlanCoverage(
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
            Grid,
            BladeM);
        SelectedSequence = BuildSequence(SelectedPlan.Runs, Grid);
        return false;
    }

    /// <summary>
    /// Tries alternate bounded cut headings when every minimum-omission cut layout
    /// is individually feasible but cannot exit toward the selected fill.
    /// </summary>
    private static Boolean TrySelectFeasibleCutCoverageCandidate
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose? Start,
        RunSequencer.Result FillSequence,
        out CoveragePlanner.PlanResult SelectedPlan,
        out RunSequencer.Result SelectedSequence
        )
    {
        ConnectorPlanner.Pose FillEntry =
            FillSequence.Runs[0].EntryPose;
        List<CoveragePlanner.PlanResult> Candidates =
            CoveragePlanner.CandidatePlans(
                Cells,
                Grid,
                BladeM,
                Start.HasValue ? (Start.Value.X, Start.Value.Y) : null,
                (FillEntry.X, FillEntry.Y))
            .GroupBy(
                Candidate => CoverageGeometrySignature(Candidate),
                StringComparer.Ordinal)
            .Select(Group => Group
                .OrderBy(Candidate => Candidate.Score)
                .ThenBy(Candidate => Candidate.HeadingDeg)
                .First())
            .OrderBy(Candidate => Candidate.OmittedCells.Count)
            .ThenBy(Candidate => Candidate.Score)
            .ThenBy(Candidate => Candidate.HeadingDeg)
            .ToList();
        foreach (CoveragePlanner.PlanResult Candidate in Candidates)
        {
            if (Candidate.Runs.Count == 0) continue;
            RunSequencer.Result Sequence = BuildSequence(
                Candidate.Runs,
                Grid,
                Start,
                FillEntry);
            if (!Sequence.Success)
            {
                Sequence = BuildFlexibleSequence(
                    Candidate.Runs,
                    Grid,
                    Start,
                    FillEntry);
            }
            if (!Sequence.Success
                || (Start.HasValue
                    && !PoseConnectsToSequence(Start.Value, Sequence, Grid))
                || !SequencesConnect(Sequence, FillSequence, Grid))
            {
                continue;
            }
            SelectedPlan = Candidate;
            SelectedSequence = Sequence;
            return true;
        }
        SelectedPlan = PlanCoverage(
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
            Grid,
            BladeM);
        SelectedSequence = BuildSequence(SelectedPlan.Runs, Grid);
        return false;
    }

    /// <summary>
    /// Jointly selects reduced cut coverage, its final orientation, and a
    /// grade-capable fill entry. Entry-pose trials are bounded globally so a
    /// difficult pair cannot multiply every coverage candidate indefinitely.
    /// </summary>
    private static Boolean TrySelectFeasibleCutFillPair
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose Start,
        Boolean GradeReturn,
        out CoveragePlanner.PlanResult SelectedCutPlan,
        out RunSequencer.Result SelectedCutSequence,
        out CoveragePlanner.PlanResult SelectedFillPlan,
        out RunSequencer.Result SelectedFillSequence
        )
    {
        List<CoveragePlanner.PlanResult> CutCandidates =
            MinimalOmissionCandidates(
                CutCells, Grid, BladeM, (Start.X, Start.Y), null);
        List<CoveragePlanner.PlanResult> FillCandidates =
            MinimalOmissionCandidates(FillCells, Grid, BladeM);
        Int32 Attempts = 0;
        foreach (Int32 RankSum in Enumerable.Range(
            0, CutCandidates.Count + FillCandidates.Count - 1))
        {
            Int32 FirstCutIndex = Math.Max(
                0, RankSum - FillCandidates.Count + 1);
            Int32 LastCutIndex = Math.Min(
                CutCandidates.Count - 1, RankSum);
            for (Int32 CutIndex = FirstCutIndex;
                CutIndex <= LastCutIndex;
                CutIndex += 1)
            {
                Int32 FillIndex = RankSum - CutIndex;
                CoveragePlanner.PlanResult CutCandidate =
                    CutCandidates[CutIndex];
                CoveragePlanner.PlanResult FillCandidate =
                    FillCandidates[FillIndex];
                foreach (ConnectorPlanner.Pose FillEntry in
                    PossibleEntryPoses(FillCandidate.Runs, Grid))
                {
                    if (Attempts >= MAX_PAIRED_CANDIDATE_ATTEMPTS)
                    {
                        goto Failure;
                    }
                    Attempts += 1;
                    RunSequencer.Result CutSequence =
                        BuildSequence(
                            CutCandidate.Runs, Grid, Start, FillEntry);
                    if (!CutSequence.Success)
                    {
                        CutSequence = BuildFlexibleSequence(
                            CutCandidate.Runs, Grid, Start, FillEntry);
                    }
                    if (!CutSequence.Success
                        || (CutSequence.Runs.Count == 0)
                        || !PoseConnectsToSequence(Start, CutSequence, Grid))
                    {
                        continue;
                    }
                    ConnectorPlanner.Pose CutExit =
                        CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose;
                    if (!TryBuildFeasibleFillCandidate(
                        FillCandidate,
                        Grid,
                        CutExit,
                        GradeReturn,
                        out RunSequencer.Result FillSequence)
                        || !SequencesConnect(
                            CutSequence, FillSequence, Grid))
                    {
                        continue;
                    }
                    SelectedCutPlan = CutCandidate;
                    SelectedCutSequence = CutSequence;
                    SelectedFillPlan = FillCandidate;
                    SelectedFillSequence = FillSequence;
                    return true;
                }
            }
        }

    Failure:
        SelectedCutPlan = PlanCoverage(
            CutCells, Grid, BladeM);
        SelectedCutSequence = BuildSequence(
            SelectedCutPlan.Runs, Grid);
        SelectedFillPlan = PlanCoverage(
            FillCells, Grid, BladeM);
        SelectedFillSequence = BuildSequence(
            SelectedFillPlan.Runs, Grid);
        return false;
    }

    /// <summary>
    /// Returns an order- and orientation-independent exact signature for one
    /// coverage decomposition. Opposite cross-axis packing often produces the
    /// same run set; sequencing that geometry twice cannot change feasibility.
    /// </summary>
    private static String CoverageGeometrySignature
        (
        CoveragePlanner.PlanResult Candidate
        )
    {
        List<String> Runs = Candidate.Runs.Select(Run =>
        {
            (Double X, Double Y) First = Run.StartXy;
            (Double X, Double Y) Second = Run.EndXy;
            if ((Second.X < First.X)
                || ((Second.X == First.X) && (Second.Y < First.Y)))
            {
                (First, Second) = (Second, First);
            }
            String Cells = String.Join(",", Run.Cells
                .OrderBy(Entry => Entry.Cell.Bx)
                .ThenBy(Entry => Entry.Cell.By)
                .ThenBy(Entry => BitConverter.DoubleToInt64Bits(Entry.DepthM))
                .Select(Entry => String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}:{1}:{2:X16}",
                    Entry.Cell.Bx,
                    Entry.Cell.By,
                    BitConverter.DoubleToInt64Bits(Entry.DepthM))));
            return String.Format(
                CultureInfo.InvariantCulture,
                "{0:X16}:{1:X16}:{2:X16}:{3:X16}:{4}",
                BitConverter.DoubleToInt64Bits(First.X),
                BitConverter.DoubleToInt64Bits(First.Y),
                BitConverter.DoubleToInt64Bits(Second.X),
                BitConverter.DoubleToInt64Bits(Second.Y),
                Cells);
        }).OrderBy(Signature => Signature, StringComparer.Ordinal).ToList();
        String Omitted = String.Join(",", Candidate.OmittedCells
            .OrderBy(Entry => Entry.Cell.Bx)
            .ThenBy(Entry => Entry.Cell.By)
            .ThenBy(Entry => BitConverter.DoubleToInt64Bits(Entry.DepthM))
            .Select(Entry => String.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}:{2:X16}",
                Entry.Cell.Bx,
                Entry.Cell.By,
                BitConverter.DoubleToInt64Bits(Entry.DepthM))));
        return String.Join("|", Runs) + "#" + Omitted;
    }

    /// <summary>Builds and fully validates one alternate fill heading.</summary>
    private static Boolean TryBuildFeasibleFillCandidate
        (
        CoveragePlanner.PlanResult Candidate,
        Grid Grid,
        ConnectorPlanner.Pose Start,
        Boolean GradeReturn,
        out RunSequencer.Result Sequence
        )
    {
        Sequence = BuildSequence(Candidate.Runs, Grid, Start, null);
        if (Candidate.Runs.Count == 0) return false;
        if (!Sequence.Success)
        {
            Sequence = BuildFlexibleSequence(
                Candidate.Runs, Grid, Start, null);
        }
        if (!Sequence.Success) return false;
        if (GradeReturn && (Sequence.Runs.Count > 1))
        {
            Sequence = LifecyclePlanner.BuildContinuousFillSequence(
                Sequence,
                Start,
                PlanningMinimumRadiusM,
                Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                Grid);
        }
        return Sequence.Success
            && PoseConnectsToSequence(Start, Sequence, Grid)
            && (!GradeReturn || SupportsGradeReturn(Sequence, Grid));
    }

    /// <summary>Validates the explicit lifecycle connector between cut exit and fill entry.</summary>
    private static Boolean SequencesConnect
        (
        RunSequencer.Result Cut,
        RunSequencer.Result Fill,
        Grid Grid
        )
    {
        if (!Cut.Success || !Fill.Success) return false;
        if ((Cut.Runs.Count == 0) || (Fill.Runs.Count == 0)) return true;
        TransitPlanner.Result Connector = TransitPlanner.Connect(
            Cut.Runs[Cut.Runs.Count - 1].ExitPose,
            Fill.Runs[0].EntryPose,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
        return Connector.Success;
    }

    /// <summary>Validates a previous-pass pose against the first remaining run in a cut-omitted pass.</summary>
    private static Boolean PoseConnectsToSequence
        (
        ConnectorPlanner.Pose Start,
        RunSequencer.Result Sequence,
        Grid Grid,
        Boolean AllowForwardDetour = false
        )
    {
        if (!Sequence.Success) return false;
        if (Sequence.Runs.Count == 0) return true;
        TransitPlanner.Result Connector = TransitPlanner.Connect(
            Start,
            Sequence.Runs[0].EntryPose,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid,
            AllowForwardDetour: AllowForwardDetour);
        return Connector.Success;
    }

    /// <summary>Validates the final run against an explicitly requested following pose.</summary>
    private static Boolean SequenceConnectsToPose
        (
        RunSequencer.Result Sequence,
        ConnectorPlanner.Pose End,
        Grid Grid
        )
    {
        if (!Sequence.Success) return false;
        if (Sequence.Runs.Count == 0) return true;
        TransitPlanner.Result Connector = TransitPlanner.Connect(
            Sequence.Runs[Sequence.Runs.Count - 1].ExitPose,
            End,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
        return Connector.Success;
    }

    /// <summary>
    /// Jointly selects consecutive fill routes when the intervening corner cut was omitted.
    /// The next pass is used as an optimization hint only after both real connectors validate.
    /// </summary>
    private static Boolean TrySelectAdjacentFills
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CurrentCells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> NextCells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose CutExit,
        Boolean GradeReturn,
        out CoveragePlanner.PlanResult SelectedCurrentPlan,
        out RunSequencer.Result SelectedCurrentSequence,
        out CoveragePlanner.PlanResult SelectedNextPlan,
        out RunSequencer.Result SelectedNextSequence
        )
    {
        List<CoveragePlanner.PlanResult> CurrentCandidates =
            MinimalOmissionCandidates(
                CurrentCells, Grid, BladeM, (CutExit.X, CutExit.Y), null);
        List<CoveragePlanner.PlanResult> NextCandidates =
            MinimalOmissionCandidates(NextCells, Grid, BladeM);
        CoveragePlanner.PlanResult? BestCurrentPlan = null;
        RunSequencer.Result? BestCurrentSequence = null;
        CoveragePlanner.PlanResult? BestNextPlan = null;
        RunSequencer.Result? BestNextSequence = null;
        Int32 BestOmittedCells = Int32.MaxValue;
        Double BestScore = Double.PositiveInfinity;

        foreach (CoveragePlanner.PlanResult NextCandidate in NextCandidates)
        {
            List<ConnectorPlanner.Pose?> Targets =
                PossibleEntryPoses(NextCandidate.Runs, Grid)
                    .Select(Pose => (ConnectorPlanner.Pose?)Pose)
                    .ToList();
            Targets.Add(null);
            foreach (CoveragePlanner.PlanResult CurrentCandidate in CurrentCandidates)
            {
                foreach (ConnectorPlanner.Pose? Target in Targets)
                {
                    RunSequencer.Result CurrentSequence = BuildSequence(
                        CurrentCandidate.Runs, Grid, CutExit, Target);
                    if (!CurrentSequence.Success
                        || (CurrentSequence.Runs.Count == 0)
                        || !PoseConnectsToSequence(CutExit, CurrentSequence, Grid)
                        || (GradeReturn && !SupportsGradeReturn(CurrentSequence, Grid)))
                    {
                        continue;
                    }
                    ConnectorPlanner.Pose Outgoing = GradeReturn
                        ? ReversePose(CurrentSequence.Runs[0].EntryPose)
                        : CurrentSequence.Runs[
                            CurrentSequence.Runs.Count - 1].ExitPose;
                    RunSequencer.Result NextSequence = BuildSequence(
                        NextCandidate.Runs, Grid, Outgoing, null);
                    if (!NextSequence.Success
                        || (NextSequence.Runs.Count == 0)
                        || !PoseConnectsToSequence(Outgoing, NextSequence, Grid))
                    {
                        continue;
                    }
                    Int32 OmittedCells = CurrentCandidate.OmittedCells.Count
                        + NextCandidate.OmittedCells.Count;
                    Double Score = CurrentCandidate.Score + NextCandidate.Score;
                    if ((OmittedCells > BestOmittedCells)
                        || ((OmittedCells == BestOmittedCells)
                            && (Score >= BestScore - Constants.NUMERIC_COMPARISON_TOLERANCE)))
                    {
                        continue;
                    }
                    BestCurrentPlan = CurrentCandidate;
                    BestCurrentSequence = CurrentSequence;
                    BestNextPlan = NextCandidate;
                    BestNextSequence = NextSequence;
                    BestOmittedCells = OmittedCells;
                    BestScore = Score;
                }
            }
        }
        if ((BestCurrentPlan != null)
            && (BestCurrentSequence != null)
            && (BestNextPlan != null)
            && (BestNextSequence != null))
        {
            SelectedCurrentPlan = BestCurrentPlan;
            SelectedCurrentSequence = BestCurrentSequence;
            SelectedNextPlan = BestNextPlan;
            SelectedNextSequence = BestNextSequence;
            return true;
        }
        SelectedCurrentPlan = PlanCoverage(CurrentCells, Grid, BladeM);
        SelectedCurrentSequence = BuildSequence(SelectedCurrentPlan.Runs, Grid);
        SelectedNextPlan = PlanCoverage(NextCells, Grid, BladeM);
        SelectedNextSequence = BuildSequence(SelectedNextPlan.Runs, Grid);
        return false;
    }

    /// <summary>Returns every prepared orientation that could begin the next coverage plan.</summary>
    private static List<ConnectorPlanner.Pose> PossibleEntryPoses
        (
        List<CoveragePlanner.Run> Runs,
        Grid Grid
        )
    {
        List<ConnectorPlanner.Pose> Output =
            new List<ConnectorPlanner.Pose>();
        Double LineupM = PlanningPreferredLineupM;
        Double MinimumRadiusM = PlanningMinimumRadiusM;
        Double SampleSpacingM = Math.Min(Constants.HALF_SCALE, Grid.GridSizeM);
        foreach (CoveragePlanner.Run Run in Runs)
        {
            CoveragePlanner.Run Reverse = ReverseRun(Run);
            Output.Add(RunSequencer.Prepare(
                Run, LineupM, MinimumRadiusM, SampleSpacingM, Grid).EntryPose);
            Output.Add(new ConnectorPlanner.Pose(
                Run.StartXy.X, Run.StartXy.Y, Run.HeadingDeg));
            Output.Add(RunSequencer.Prepare(
                Reverse, LineupM, MinimumRadiusM, SampleSpacingM, Grid).EntryPose);
            Output.Add(new ConnectorPlanner.Pose(
                Reverse.StartXy.X,
                Reverse.StartXy.Y,
                Reverse.HeadingDeg));
        }
        return Output
            .GroupBy(Pose => String.Format(
                CultureInfo.InvariantCulture,
                "{0:X16}:{1:X16}:{2:X16}",
                BitConverter.DoubleToInt64Bits(Pose.X),
                BitConverter.DoubleToInt64Bits(Pose.Y),
                BitConverter.DoubleToInt64Bits(Pose.HeadingDeg % Constants.DEGREES_PER_TURN)))
            .Select(Group => Group.First())
            .ToList();
    }

    /// <summary>
    /// Reorients the preceding fill together with the current cut and fill when a late
    /// edge omission invalidates the connector anticipated by the preceding pass.
    /// </summary>
    private static Boolean TryBacktrackPreviousFillAndCurrentPass
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PreviousFillCells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CurrentCutCells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CurrentFillCells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose PreviousCutExit,
        Boolean GradeReturn,
        out CoveragePlanner.PlanResult SelectedPreviousFillPlan,
        out RunSequencer.Result SelectedPreviousFillSequence,
        out CoveragePlanner.PlanResult SelectedCutPlan,
        out RunSequencer.Result SelectedCutSequence,
        out CoveragePlanner.PlanResult SelectedFillPlan,
        out RunSequencer.Result SelectedFillSequence,
        Action<String>? Diagnostic = null
        )
    {
        List<CoveragePlanner.PlanResult> PreviousFillCandidates =
            MinimalOmissionCandidates(
                PreviousFillCells,
                Grid,
                BladeM,
                (PreviousCutExit.X, PreviousCutExit.Y),
                null);
        // If every complete cut layout is unreachable, retain higher-omission
        // layouts as a controlled final recovery. RankedTriples below guarantees
        // that no such layout is tried before every lower-omission alternative.
        List<CoveragePlanner.PlanResult> CutCandidates =
            OrderedCoverageCandidates(CurrentCutCells, Grid, BladeM);
        List<CoveragePlanner.PlanResult> FillCandidates =
            MinimalOmissionCandidates(
                CurrentFillCells, Grid, BladeM);
        CoveragePlanner.PlanResult? BestPreviousFillPlan = null;
        RunSequencer.Result? BestPreviousFillSequence = null;
        CoveragePlanner.PlanResult? BestCutPlan = null;
        RunSequencer.Result? BestCutSequence = null;
        CoveragePlanner.PlanResult? BestFillPlan = null;
        RunSequencer.Result? BestFillSequence = null;
        Int32 BestOmittedCells = Int32.MaxValue;
        Double BestScore = Double.PositiveInfinity;
        Int32 MinimumOmittedCells = PreviousFillCandidates[0].OmittedCells.Count
            + CutCandidates[0].OmittedCells.Count
            + FillCandidates[0].OmittedCells.Count;
        Int32 CandidateAttempts = 0;
        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "whole_plan backtrack_candidates previous_fills={0} cuts={1} fills={2} minimum_omitted={3} cut_omission_tiers={4} limit={5}",
            PreviousFillCandidates.Count,
            CutCandidates.Count,
            FillCandidates.Count,
            MinimumOmittedCells,
            String.Join(",", CutCandidates
                .GroupBy(Candidate => Candidate.OmittedCells.Count)
                .OrderBy(Group => Group.Key)
                .Select(Group => String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}:{1}",
                    Group.Key,
                    Group.Count()))),
            MAX_BACKTRACK_CANDIDATE_ATTEMPTS));

        RunSequencer.Result?[] ProvisionalFills =
            new RunSequencer.Result?[FillCandidates.Count];
        List<ConnectorPlanner.Pose>?[] CutEntryTargetsByCandidate =
            new List<ConnectorPlanner.Pose>?[CutCandidates.Count];
        Dictionary<(Int32 PreviousFillIndex, Int32 CutIndex, Int32 TargetIndex),
            (RunSequencer.Result Sequence,
                ConnectorPlanner.Pose Outgoing)?> PreviousOptions =
            new Dictionary<(Int32 PreviousFillIndex, Int32 CutIndex,
                Int32 TargetIndex),
                (RunSequencer.Result Sequence,
                    ConnectorPlanner.Pose Outgoing)?>();
        List<(Int32 PreviousFillIndex, Int32 CutIndex, Int32 FillIndex)>
            RankedTriples = Enumerable.Range(0, PreviousFillCandidates.Count)
                .SelectMany(PreviousFillIndex =>
                    Enumerable.Range(0, CutCandidates.Count)
                        .SelectMany(CutIndex =>
                            Enumerable.Range(0, FillCandidates.Count)
                                .Select(FillIndex => (
                                    PreviousFillIndex,
                                    CutIndex,
                                    FillIndex))))
                .OrderBy(Triple =>
                    PreviousFillCandidates[Triple.PreviousFillIndex]
                        .OmittedCells.Count
                    + CutCandidates[Triple.CutIndex].OmittedCells.Count
                    + FillCandidates[Triple.FillIndex].OmittedCells.Count)
                .ThenBy(Triple => Triple.PreviousFillIndex
                    + Triple.CutIndex + Triple.FillIndex)
                .ThenBy(Triple => Math.Max(
                    Triple.PreviousFillIndex,
                    Math.Max(Triple.CutIndex, Triple.FillIndex)))
                .ThenBy(Triple => Triple.FillIndex)
                .ThenBy(Triple => Triple.CutIndex)
                .ThenBy(Triple => Triple.PreviousFillIndex)
                .ToList();
        foreach ((Int32 PreviousFillIndex, Int32 CutIndex, Int32 FillIndex) Triple
            in RankedTriples)
        {
            CoveragePlanner.PlanResult PreviousFillCandidate =
                PreviousFillCandidates[Triple.PreviousFillIndex];
            CoveragePlanner.PlanResult CutCandidate =
                CutCandidates[Triple.CutIndex];
            CoveragePlanner.PlanResult FillCandidate =
                FillCandidates[Triple.FillIndex];
            RunSequencer.Result ProvisionalFill =
                ProvisionalFills[Triple.FillIndex]
                ?? BuildSequence(FillCandidate.Runs, Grid);
            ProvisionalFills[Triple.FillIndex] = ProvisionalFill;
            if (!ProvisionalFill.Success || (ProvisionalFill.Runs.Count == 0)) continue;
            if (CutCandidate.Runs.Count == 0) continue;
            ConnectorPlanner.Pose FillEntry =
                ProvisionalFill.Runs[0].EntryPose;
            List<ConnectorPlanner.Pose> CutEntryTargets =
                CutEntryTargetsByCandidate[Triple.CutIndex]
                ?? PossibleEntryPoses(CutCandidate.Runs, Grid);
            CutEntryTargetsByCandidate[Triple.CutIndex] = CutEntryTargets;
            for (Int32 TargetIndex = 0;
                TargetIndex < CutEntryTargets.Count;
                TargetIndex += 1)
            {
                ConnectorPlanner.Pose CutEntryTarget =
                    CutEntryTargets[TargetIndex];
                CandidateAttempts += 1;
                if ((CandidateAttempts % CANDIDATE_PROGRESS_INTERVAL) == 0)
                {
                    ThrowIfCancellationRequested();
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan backtrack_progress attempts={0} limit={1} cached_previous_options={2}",
                        CandidateAttempts,
                        MAX_BACKTRACK_CANDIDATE_ATTEMPTS,
                        PreviousOptions.Count));
                }
                if (CandidateAttempts > MAX_BACKTRACK_CANDIDATE_ATTEMPTS)
                {
                    goto BacktrackSearchComplete;
                }
                (Int32 PreviousFillIndex, Int32 CutIndex, Int32 TargetIndex)
                    PreviousKey = (
                        Triple.PreviousFillIndex,
                        Triple.CutIndex,
                        TargetIndex);
                if (!PreviousOptions.TryGetValue(
                    PreviousKey,
                    out (RunSequencer.Result Sequence,
                        ConnectorPlanner.Pose Outgoing)? PreviousOption))
                {
                    RunSequencer.Result PreviousFillSequenceCandidate =
                            BuildSequence(
                                PreviousFillCandidate.Runs,
                                Grid,
                                PreviousCutExit,
                                CutEntryTarget);
                    if (GradeReturn
                        && PreviousFillSequenceCandidate.Success
                        && (PreviousFillSequenceCandidate.Runs.Count > 1))
                    {
                        PreviousFillSequenceCandidate =
                                LifecyclePlanner.BuildContinuousFillSequence(
                                    PreviousFillSequenceCandidate,
                                    PreviousCutExit,
                                    PlanningMinimumRadiusM,
                                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                                    Grid);
                    }
                    if (!PreviousFillSequenceCandidate.Success
                        || (PreviousFillSequenceCandidate.Runs.Count == 0)
                        || !PoseConnectsToSequence(
                            PreviousCutExit,
                            PreviousFillSequenceCandidate,
                            Grid)
                        || (GradeReturn
                            && !SupportsGradeReturn(
                                PreviousFillSequenceCandidate,
                                Grid,
                                FillSequencePrepared: true)))
                    {
                        PreviousOption = null;
                    }
                    else
                    {
                        ConnectorPlanner.Pose PreviousOutgoingCandidate =
                            GradeReturn
                                ? ReversePose(
                                    PreviousFillSequenceCandidate.Runs[0].EntryPose)
                                : PreviousFillSequenceCandidate.Runs[
                                    PreviousFillSequenceCandidate.Runs.Count - 1]
                                    .ExitPose;
                        PreviousOption = (
                            PreviousFillSequenceCandidate,
                            PreviousOutgoingCandidate);
                    }
                    PreviousOptions[PreviousKey] = PreviousOption;
                }
                if (!PreviousOption.HasValue) continue;
                RunSequencer.Result PreviousFillSequence =
                    PreviousOption.Value.Sequence;
                ConnectorPlanner.Pose PreviousOutgoing =
                    PreviousOption.Value.Outgoing;
                        RunSequencer.Result CutSequence = BuildSequence(
                            CutCandidate.Runs, Grid, PreviousOutgoing, FillEntry);
                        if (!CutSequence.Success
                            || !PoseConnectsToSequence(
                                PreviousOutgoing, CutSequence, Grid))
                        {
                            continue;
                        }
                        ConnectorPlanner.Pose CutExit =
                            CutSequence.Runs[CutSequence.Runs.Count - 1].ExitPose;
                        RunSequencer.Result FillSequence = BuildSequence(
                            FillCandidate.Runs, Grid, CutExit, null);
                        if (GradeReturn
                            && FillSequence.Success
                            && (FillSequence.Runs.Count > 1))
                        {
                            FillSequence =
                                LifecyclePlanner.BuildContinuousFillSequence(
                                    FillSequence,
                                    CutExit,
                                    PlanningMinimumRadiusM,
                                    Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                                    Grid);
                        }
                        if (!FillSequence.Success
                            || !SequencesConnect(CutSequence, FillSequence, Grid)
                            || (GradeReturn && !SupportsGradeReturn(
                                FillSequence,
                                Grid,
                                FillSequencePrepared: true)))
                        {
                            continue;
                        }
                        Int32 OmittedCells = PreviousFillCandidate.OmittedCells.Count
                            + CutCandidate.OmittedCells.Count
                            + FillCandidate.OmittedCells.Count;
                        Double Score = PreviousFillCandidate.Score
                            + CutCandidate.Score
                            + FillCandidate.Score;
                        if ((OmittedCells > BestOmittedCells)
                            || ((OmittedCells == BestOmittedCells)
                                && (Score >= BestScore - Constants.NUMERIC_COMPARISON_TOLERANCE)))
                        {
                            continue;
                        }
                        BestPreviousFillPlan = PreviousFillCandidate;
                        BestPreviousFillSequence = PreviousFillSequence;
                        BestCutPlan = CutCandidate;
                        BestCutSequence = CutSequence;
                        BestFillPlan = FillCandidate;
                        BestFillSequence = FillSequence;
                        BestOmittedCells = OmittedCells;
                        BestScore = Score;
                        SelectedPreviousFillPlan = PreviousFillCandidate;
                        SelectedPreviousFillSequence = PreviousFillSequence;
                        SelectedCutPlan = CutCandidate;
                        SelectedCutSequence = CutSequence;
                        SelectedFillPlan = FillCandidate;
                        SelectedFillSequence = FillSequence;
                        Diagnostic?.Invoke(String.Format(
                            CultureInfo.InvariantCulture,
                            "whole_plan backtrack_result attempts={0} selected=True previous_fill_index={1} cut_index={2} fill_index={3} omitted_cells={4} additional_omitted={5}",
                            CandidateAttempts,
                            Triple.PreviousFillIndex,
                            Triple.CutIndex,
                            Triple.FillIndex,
                            OmittedCells,
                            OmittedCells - MinimumOmittedCells));
                        return true;
            }
        }
    BacktrackSearchComplete:
        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "whole_plan backtrack_result attempts={0} selected={1} exhausted={2}",
            CandidateAttempts,
            BestPreviousFillPlan != null,
            CandidateAttempts > MAX_BACKTRACK_CANDIDATE_ATTEMPTS));
        if ((BestPreviousFillPlan != null)
            && (BestPreviousFillSequence != null)
            && (BestCutPlan != null)
            && (BestCutSequence != null)
            && (BestFillPlan != null)
            && (BestFillSequence != null))
        {
            SelectedPreviousFillPlan = BestPreviousFillPlan;
            SelectedPreviousFillSequence = BestPreviousFillSequence;
            SelectedCutPlan = BestCutPlan;
            SelectedCutSequence = BestCutSequence;
            SelectedFillPlan = BestFillPlan;
            SelectedFillSequence = BestFillSequence;
            return true;
        }
        SelectedPreviousFillPlan = PlanCoverage(
            PreviousFillCells, Grid, BladeM);
        SelectedPreviousFillSequence = BuildSequence(SelectedPreviousFillPlan.Runs, Grid);
        SelectedCutPlan = PlanCoverage(CurrentCutCells, Grid, BladeM);
        SelectedCutSequence = BuildSequence(SelectedCutPlan.Runs, Grid);
        SelectedFillPlan = PlanCoverage(CurrentFillCells, Grid, BladeM);
        SelectedFillSequence = BuildSequence(SelectedFillPlan.Runs, Grid);
        return false;
    }

    /// <summary>
    /// Reorients the preceding cut before retrying the bounded three-way recovery.
    /// Only distinct forward exits of the already-selected cut geometry are tried,
    /// so this adds sequencing freedom without changing the preceding cut coverage.
    /// </summary>
    private static Boolean TryBacktrackPreviousCutAndCurrentPass
        (
        RunSequencer.Result ExistingPreviousCut,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PreviousFillCells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CurrentCutCells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CurrentFillCells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose? PreviousIncoming,
        ConnectorPlanner.Pose ExistingPreviousCutExit,
        Boolean GradeReturn,
        out RunSequencer.Result SelectedPreviousCut,
        out CoveragePlanner.PlanResult SelectedPreviousFillPlan,
        out RunSequencer.Result SelectedPreviousFillSequence,
        out CoveragePlanner.PlanResult SelectedCutPlan,
        out RunSequencer.Result SelectedCutSequence,
        out CoveragePlanner.PlanResult SelectedFillPlan,
        out RunSequencer.Result SelectedFillSequence,
        Action<String>? Diagnostic = null
        )
    {
        List<CoveragePlanner.Run> PreviousCutRuns =
            ExistingPreviousCut.Runs
                .Select(Run => Run.Run)
                .ToList();
        List<ConnectorPlanner.Pose> PreviousFillEntries =
            MinimalOmissionCandidates(PreviousFillCells, Grid, BladeM)
                .SelectMany(Candidate => PossibleEntryPoses(Candidate.Runs, Grid))
                .GroupBy(Pose => String.Format(
                    CultureInfo.InvariantCulture,
                    "{0:F2},{1:F2},{2:F1}",
                    Pose.X,
                    Pose.Y,
                    NormalizeHeading(Pose.HeadingDeg)),
                    StringComparer.Ordinal)
                .Select(Group => Group.First())
                .ToList();
        List<RunSequencer.Result> PreviousCutOptions =
            new List<RunSequencer.Result>();
        foreach (ConnectorPlanner.Pose FillEntry in PreviousFillEntries)
        {
            RunSequencer.Result Candidate = BuildSequence(
                PreviousCutRuns,
                Grid,
                PreviousIncoming,
                FillEntry);
            if (!Candidate.Success || (Candidate.Runs.Count == 0)) continue;
            if (PreviousIncoming.HasValue
                && !PoseConnectsToSequence(
                    PreviousIncoming.Value,
                    Candidate,
                    Grid))
            {
                continue;
            }
            if (!SequenceConnectsToPose(Candidate, FillEntry, Grid)) continue;
            ConnectorPlanner.Pose Exit = Candidate.Runs[
                Candidate.Runs.Count - 1].ExitPose;
            if (PoseApproximatelyEquals(Exit, ExistingPreviousCutExit)) continue;
            if (PreviousCutOptions.Any(Option => PoseApproximatelyEquals(
                Option.Runs[Option.Runs.Count - 1].ExitPose,
                Exit)))
            {
                continue;
            }
            PreviousCutOptions.Add(Candidate);
        }
        Diagnostic?.Invoke(String.Format(
            CultureInfo.InvariantCulture,
            "whole_plan deep_backtrack_candidates previous_fill_entries={0} distinct_previous_cut_exits={1}",
            PreviousFillEntries.Count,
            PreviousCutOptions.Count));
        foreach (RunSequencer.Result PreviousCutOption
            in PreviousCutOptions)
        {
            ConnectorPlanner.Pose PreviousCutExit =
                PreviousCutOption.Runs[
                    PreviousCutOption.Runs.Count - 1].ExitPose;
            if (TryBacktrackPreviousFillAndCurrentPass(
                PreviousFillCells,
                CurrentCutCells,
                CurrentFillCells,
                Grid,
                BladeM,
                PreviousCutExit,
                GradeReturn,
                out SelectedPreviousFillPlan,
                out SelectedPreviousFillSequence,
                out SelectedCutPlan,
                out SelectedCutSequence,
                out SelectedFillPlan,
                out SelectedFillSequence,
                Diagnostic))
            {
                SelectedPreviousCut = PreviousCutOption;
                return true;
            }
        }
        SelectedPreviousCut = ExistingPreviousCut;
        SelectedPreviousFillPlan = PlanCoverage(
            PreviousFillCells, Grid, BladeM);
        SelectedPreviousFillSequence = BuildSequence(
            SelectedPreviousFillPlan.Runs, Grid);
        SelectedCutPlan = PlanCoverage(
            CurrentCutCells, Grid, BladeM);
        SelectedCutSequence = BuildSequence(SelectedCutPlan.Runs, Grid);
        SelectedFillPlan = PlanCoverage(
            CurrentFillCells, Grid, BladeM);
        SelectedFillSequence = BuildSequence(SelectedFillPlan.Runs, Grid);
        return false;
    }

    /// <summary>Returns the final forward pose after one completed pass.</summary>
    private static ConnectorPlanner.Pose? PassOutgoingPose
        (
        LifecyclePlanner.PassPlan Pass,
        Boolean GradeReturn
        )
    {
        if (Pass.Fill.Runs.Count > 0)
        {
            return GradeReturn
                ? ReversePose(Pass.Fill.Runs[0].EntryPose)
                : Pass.Fill.Runs[Pass.Fill.Runs.Count - 1].ExitPose;
        }
        if (Pass.Cut.Runs.Count > 0)
        {
            return Pass.Cut.Runs[Pass.Cut.Runs.Count - 1].ExitPose;
        }
        return null;
    }

    /// <summary>Compares two poses at the sequencer's practical cache precision.</summary>
    private static Boolean PoseApproximatelyEquals
        (
        ConnectorPlanner.Pose First,
        ConnectorPlanner.Pose Second
        )
    {
        return (Math.Abs(First.X - Second.X) <= ENDPOINT_MATCH_TOLERANCE_M)
            && (Math.Abs(First.Y - Second.Y) <= ENDPOINT_MATCH_TOLERANCE_M)
            && (Math.Abs(NormalizeHeading(First.HeadingDeg - Second.HeadingDeg))
                <= 0.1
                || Math.Abs(
                    NormalizeHeading(First.HeadingDeg - Second.HeadingDeg) - Constants.DEGREES_PER_TURN)
                    <= 0.1);
    }

    /// <summary>Normalizes a heading to [0, 360).</summary>
    private static Double NormalizeHeading(Double HeadingDeg)
    {
        Double Output = HeadingDeg % Constants.DEGREES_PER_TURN;
        return Output < 0.0 ? Output + Constants.DEGREES_PER_TURN : Output;
    }

    /// <summary>Reverses a coverage run without changing its assigned work cells.</summary>
    private static CoveragePlanner.Run ReverseRun
        (
        CoveragePlanner.Run Run
        )
    {
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Run.Cells);
        Cells.Reverse();
        return new CoveragePlanner.Run(
            Cells,
            Run.EndXy,
            Run.StartXy,
            Run.HeadingDeg + Constants.DEGREES_PER_HALF_TURN,
            Run.MaximumLateralErrorM);
    }

    /// <summary>Returns the same position facing in the opposite direction.</summary>
    private static ConnectorPlanner.Pose ReversePose
        (
        ConnectorPlanner.Pose Pose
        )
    {
        return new ConnectorPlanner.Pose(
            Pose.X, Pose.Y, Pose.HeadingDeg + Constants.DEGREES_PER_HALF_TURN);
    }

    /// <summary>
    /// Finds a feasible incoming edge fill using the smallest tested boundary-cell omission set.
    /// </summary>
    private static Boolean TryFillWithMinimalAdditionalEdgeOmission
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose Start,
        Boolean GradeReturn,
        out CoveragePlanner.PlanResult SelectedPlan,
        out RunSequencer.Result SelectedSequence
        )
    {
        FieldEdgePolicy EdgePolicy =
            new FieldEdgePolicy(Grid, BladeM);
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> EdgeCells = Cells
            .Where(Entry => EdgePolicy.IsEdgeWorkCell(Entry.Cell))
            .ToList();
        Int32 MaximumAdditionalOmissions = Math.Min(3, EdgeCells.Count);
        for (Int32 OmissionCount = 1;
            OmissionCount <= MaximumAdditionalOmissions;
            OmissionCount += 1)
        {
            CoveragePlanner.PlanResult? BestPlan = null;
            RunSequencer.Result? BestSequence = null;
            Double BestScore = Double.PositiveInfinity;
            for (Int32 First = 0; First < EdgeCells.Count; First += 1)
            {
                Int32 SecondStart = OmissionCount >= 2 ? First + 1 : EdgeCells.Count;
                Int32 SecondEnd = OmissionCount >= 2 ? EdgeCells.Count : EdgeCells.Count + 1;
                for (Int32 Second = SecondStart; Second < SecondEnd; Second += 1)
                {
                    Int32 ThirdStart = OmissionCount >= 3 ? Second + 1 : EdgeCells.Count;
                    Int32 ThirdEnd = OmissionCount >= 3 ? EdgeCells.Count : EdgeCells.Count + 1;
                    for (Int32 Third = ThirdStart; Third < ThirdEnd; Third += 1)
                    {
                        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Removed =
                            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                            {
                                EdgeCells[First],
                            };
                        if (OmissionCount >= 2) Removed.Add(EdgeCells[Second]);
                        if (OmissionCount >= 3) Removed.Add(EdgeCells[Third]);
                        if (!TryBuildFillAfterOmissions(
                            Cells,
                            Removed,
                            Grid,
                            BladeM,
                            Start,
                            GradeReturn,
                            out CoveragePlanner.PlanResult CandidatePlan,
                            out RunSequencer.Result CandidateSequence))
                        {
                            continue;
                        }
                        if (CandidatePlan.Score >= BestScore - Constants.NUMERIC_COMPARISON_TOLERANCE) continue;
                        BestPlan = CandidatePlan;
                        BestSequence = CandidateSequence;
                        BestScore = CandidatePlan.Score;
                    }
                }
            }
            if ((BestPlan != null) && (BestSequence != null))
            {
                SelectedPlan = BestPlan;
                SelectedSequence = BestSequence;
                return true;
            }
        }
        SelectedPlan = PlanCoverage(
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(), Grid, BladeM);
        SelectedSequence = BuildSequence(SelectedPlan.Runs, Grid);
        return false;
    }

    /// <summary>
    /// Removes the smallest bounded set of edge cut cells needed to obtain a
    /// complete forward-only inbound and cut-to-fill connection. Compact runs
    /// whose physical endpoints touch the edge zone are included even when their
    /// cell centers lie just beyond the one-cell classification threshold.
    /// </summary>
    private static Boolean TryCutWithMinimalAdditionalEdgeOmission
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose Start,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells,
        CoveragePlanner.PlanResult FillPlan,
        RunSequencer.Result FillSequence,
        Boolean GradeReturn,
        IReadOnlyList<IReadOnlyCollection<(Int32 Bx, Int32 By)>>
            PreferredRunCellSets,
        out CoveragePlanner.PlanResult SelectedPlan,
        out RunSequencer.Result SelectedSequence,
        out CoveragePlanner.PlanResult SelectedFillPlan,
        out RunSequencer.Result SelectedFillSequence,
        Action<String>? Diagnostic = null
        )
    {
        SelectedFillPlan = FillPlan;
        SelectedFillSequence = FillSequence;
        FieldEdgePolicy EdgePolicy =
            new FieldEdgePolicy(Grid, Grid.GridSizeM);
        const Int32 MAXIMUM_COMPACT_EDGE_RUN_CELLS = 2;
        List<CoveragePlanner.Run> CompactEndpointEdgeRuns =
            OrderedCoverageCandidates(Cells, Grid, BladeM)
                .SelectMany(Candidate => Candidate.Runs)
                .Where(Run => Run.Cells.Count <= MAXIMUM_COMPACT_EDGE_RUN_CELLS)
                .Where(Run => EdgePolicy.IsFieldPointNearOuterEdge(
                        Run.StartXy.X, Run.StartXy.Y)
                    || EdgePolicy.IsFieldPointNearOuterEdge(
                        Run.EndXy.X, Run.EndXy.Y))
                .ToList();
        HashSet<(Int32 Bx, Int32 By)> CompactEndpointEdgeCells =
            CompactEndpointEdgeRuns
                .SelectMany(Run => Run.Cells.Select(Entry => Entry.Cell))
                .ToHashSet();
        HashSet<(Int32 Bx, Int32 By)> PreferredRunCells = PreferredRunCellSets
            .SelectMany(Set => Set)
            .ToHashSet();
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> EdgeCells = Cells
            .Where(Entry => (PreferredRunCellSets.Count > 0)
                || EdgePolicy.IsEdgeWorkCell(Entry.Cell)
                || CompactEndpointEdgeCells.Contains(Entry.Cell)
                || PreferredRunCells.Contains(Entry.Cell))
            .OrderBy(Entry => Entry.Cell.Bx)
            .ThenBy(Entry => Entry.Cell.By)
            .ToList();
        const Int32 MAXIMUM_OMISSION_SETS_PER_TIER = 128;
        Int32 MaximumAdditionalOmissions = Math.Min(6, EdgeCells.Count);
        ConnectorPlanner.Pose FillEntry =
            FillSequence.Runs[0].EntryPose;
        // A stacked lift lists the same cell twice. The omission index keeps the first.
        Dictionary<(Int32 Bx, Int32 By), Int32> EdgeCellIndices =
            new Dictionary<(Int32 Bx, Int32 By), Int32>();
        for (Int32 Index = 0; Index < EdgeCells.Count; Index += 1)
        {
            (Int32 Bx, Int32 By) Cell = EdgeCells[Index].Cell;
            if (!EdgeCellIndices.ContainsKey(Cell))
            {
                EdgeCellIndices.Add(Cell, Index);
            }
        }
        HashSet<String> CompactRunRemovalKeys = CompactEndpointEdgeRuns
            .Select(Run => Run.Cells
                .Select(Entry => Entry.Cell)
                .Where(Cell => EdgeCellIndices.ContainsKey(Cell))
                .Select(Cell => EdgeCellIndices[Cell])
                .Distinct()
                .OrderBy(Index => Index)
                .ToArray())
            .Where(Set => (Set.Length > 0)
                && (Set.Length <= MaximumAdditionalOmissions))
            .Select(Set => String.Join(",", Set))
            .ToHashSet(StringComparer.Ordinal);
        List<Int32[]> PreferredRunRemovalSets = PreferredRunCellSets
            .Select(Set => Set
                .Where(Cell => EdgeCellIndices.ContainsKey(Cell))
                .Select(Cell => EdgeCellIndices[Cell])
                .Distinct()
                .OrderBy(Index => Index)
                .ToArray())
            .Where(Set => (Set.Length > 0)
                && (Set.Length <= MaximumAdditionalOmissions))
            .ToList();
        HashSet<String> PreferredRunRemovalKeys = PreferredRunRemovalSets
            .Select(Set => String.Join(",", Set))
            .ToHashSet(StringComparer.Ordinal);
        List<Int32[]> PreferredRunSubsetSets = PreferredRunRemovalSets
            .SelectMany(Set => Enumerable.Range(1, Set.Length)
                .SelectMany(Count => EnumerateIndexCombinations(
                    Set.Length, Count, MAXIMUM_OMISSION_SETS_PER_TIER)
                    .Select(Subset => Subset.Select(Index => Set[Index])
                        .OrderBy(Index => Index)
                        .ToArray())))
            .GroupBy(Set => String.Join(",", Set), StringComparer.Ordinal)
            .Select(Group => Group.First())
            .ToList();
        List<Int32[]> ConflictExpansionSets = new List<Int32[]>();
        List<Int32[]> PriorityRemovalSets = BuildPriorityEdgeRemovalSets(
            Cells,
            EdgeCells,
            EdgeCellIndices,
            Grid,
            BladeM,
            MaximumAdditionalOmissions)
            .OrderBy(Set => Set.Length)
            .ThenBy(Set => PreferredRunRemovalKeys.Contains(
                String.Join(",", Set)) ? 0 : 1)
            .ThenBy(Set => CompactRunRemovalKeys.Contains(
                String.Join(",", Set)) ? 0 : 1)
            .ThenBy(Set => String.Join(",", Set), StringComparer.Ordinal)
            .ToList();
        for (Int32 OmissionCount = 1;
            OmissionCount <= MaximumAdditionalOmissions;
            OmissionCount += 1)
        {
            Int32 OmissionSets = 0;
            HashSet<String> SeenSets = new HashSet<String>(StringComparer.Ordinal);
            IEnumerable<Int32[]> CandidateRemovalSets =
                PreferredRunSubsetSets.Count > 0
                    ? PreferredRunSubsetSets
                        .Where(Set => Set.Length == OmissionCount)
                    : PriorityRemovalSets
                        .Where(Set => Set.Length == OmissionCount)
                        .Concat(EnumerateIndexCombinations(
                            EdgeCells.Count,
                            OmissionCount,
                            MAXIMUM_OMISSION_SETS_PER_TIER));
            foreach (Int32[] RemovedIndices in CandidateRemovalSets)
            {
                String RemovalKey = String.Join(",", RemovedIndices);
                if (!SeenSets.Add(RemovalKey)) continue;
                if (OmissionSets >= MAXIMUM_OMISSION_SETS_PER_TIER) break;
                OmissionSets += 1;
                if (PreferredRunRemovalKeys.Contains(RemovalKey))
                {
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan infeasible_run_omission_candidate removed={0} set={1} cells=[{2}]",
                        OmissionCount,
                        RemovalKey,
                        String.Join(",", RemovedIndices.Select(Index =>
                            String.Format(
                                CultureInfo.InvariantCulture,
                                "{0}:{1}",
                                EdgeCells[Index].Cell.Bx,
                                EdgeCells[Index].Cell.By)))));
                }
                if (CompactRunRemovalKeys.Contains(RemovalKey))
                {
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan compact_edge_run_omission_candidate removed={0} set={1} cells=[{2}]",
                        OmissionCount,
                        RemovalKey,
                        String.Join(",", RemovedIndices.Select(Index =>
                            String.Format(
                                CultureInfo.InvariantCulture,
                                "{0}:{1}",
                                EdgeCells[Index].Cell.Bx,
                                EdgeCells[Index].Cell.By)))));
                }
                if ((OmissionSets % OMISSION_PROGRESS_INTERVAL) == 0)
                {
                    ThrowIfCancellationRequested();
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan edge_cut_omission_progress removed={0} sets_tested={1} limit={2}",
                        OmissionCount,
                        OmissionSets,
                        MAXIMUM_OMISSION_SETS_PER_TIER));
                }
                HashSet<(Int32 Bx, Int32 By)> RemovedCells = RemovedIndices
                    .Select(Index => EdgeCells[Index].Cell)
                    .ToHashSet();
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Remaining = Cells
                    .Where(Entry => !RemovedCells.Contains(Entry.Cell))
                    .ToList();
                const Int32 MAXIMUM_DETOUR_COVERAGE_CANDIDATES = 1;
                Boolean JointFillRecoveryAttempted = false;
                List<CoveragePlanner.PlanResult>
                    DetourCoverageCandidates =
                        new List<CoveragePlanner.PlanResult>();
                foreach (CoveragePlanner.PlanResult Candidate in
                    OrderedCoverageCandidates(
                        Remaining,
                        Grid,
                        BladeM,
                        (Start.X, Start.Y),
                        (FillEntry.X, FillEntry.Y)))
                {
                    if (Candidate.Runs.Count == 0) continue;
                    RunSequencer.Result Sequence = BuildSequence(
                        Candidate.Runs,
                        Grid,
                        Start,
                        FillEntry);
                    if (!Sequence.Success)
                    {
                        Sequence = BuildFlexibleSequence(
                            Candidate.Runs,
                            Grid,
                            Start,
                            FillEntry);
                    }
                    if (!Sequence.Success
                        || !PoseConnectsToSequence(Start, Sequence, Grid)
                        || !SequencesConnect(Sequence, FillSequence, Grid))
                    {
                        if (!JointFillRecoveryAttempted)
                        {
                            JointFillRecoveryAttempted = true;
                            if (TrySelectFeasibleCutFillPair(
                                Remaining,
                                FillCells,
                                Grid,
                                BladeM,
                                Start,
                                GradeReturn,
                                out CoveragePlanner.PlanResult
                                    AlternativeCut,
                                out RunSequencer.Result
                                    AlternativeCutSequence,
                                out CoveragePlanner.PlanResult
                                    AlternativeFill,
                                out RunSequencer.Result
                                    AlternativeFillSequence))
                            {
                                List<((Int32 Bx, Int32 By) Cell,
                                    Double DepthM)> JointOmitted =
                                        new List<((Int32, Int32), Double)>(
                                            AlternativeCut.OmittedCells);
                                JointOmitted.AddRange(RemovedIndices.Select(
                                    Index => EdgeCells[Index]));
                                SelectedPlan =
                                    new CoveragePlanner.PlanResult(
                                        AlternativeCut.HeadingDeg,
                                        AlternativeCut.Runs,
                                        AlternativeCut.ConnectorDistanceM,
                                        AlternativeCut.AnchorDistanceM,
                                        AlternativeCut.Score,
                                        JointOmitted,
                                        AlternativeCut.ShortRunOmittedCells);
                                SelectedSequence = AlternativeCutSequence;
                                SelectedFillPlan = AlternativeFill;
                                SelectedFillSequence =
                                    AlternativeFillSequence;
                                Diagnostic?.Invoke(String.Format(
                                    CultureInfo.InvariantCulture,
                                    "whole_plan edge_cut_omission_joint_fill_result removed={0} sets_tested={1} cut_heading={2:F1} fill_heading={3:F1} total_omitted={4}",
                                    OmissionCount,
                                    OmissionSets,
                                    AlternativeCut.HeadingDeg,
                                    AlternativeFill.HeadingDeg,
                                    JointOmitted.Count));
                                return true;
                            }
                        }
                        if (DetourCoverageCandidates.Count
                            < MAXIMUM_DETOUR_COVERAGE_CANDIDATES)
                        {
                            DetourCoverageCandidates.Add(Candidate);
                        }
                        continue;
                    }
                    List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Omitted =
                        new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(
                            Candidate.OmittedCells);
                    Omitted.AddRange(RemovedIndices.Select(Index => EdgeCells[Index]));
                    SelectedPlan = new CoveragePlanner.PlanResult(
                        Candidate.HeadingDeg,
                        Candidate.Runs,
                        Candidate.ConnectorDistanceM,
                        Candidate.AnchorDistanceM,
                        Candidate.Score,
                        Omitted,
                        Candidate.ShortRunOmittedCells);
                    SelectedSequence = Sequence;
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan edge_cut_omission_result removed={0} sets_tested={1} coverage_omitted={2} total_omitted={3}",
                        OmissionCount,
                        OmissionSets,
                        Candidate.OmittedCells.Count,
                        Omitted.Count));
                    return true;
                }
                foreach (CoveragePlanner.PlanResult Candidate in
                    DetourCoverageCandidates)
                {
                    RunSequencer.Result Sequence =
                        RunSequencer.OptimizeFlexibleEndpoints(
                            Candidate.Runs,
                            Start,
                            FillEntry,
                            PlanningPreferredLineupM,
                            PlanningMinimumRadiusM,
                            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
                            Grid,
                            AllowForwardDetour: true);
                    if (!Sequence.Success
                        || !PoseConnectsToSequence(Start, Sequence, Grid)
                        || !SequencesConnect(Sequence, FillSequence, Grid))
                    {
                        foreach (Int32 RunIndex in
                            Sequence.InfeasibleRunIndices)
                        {
                            if ((RunIndex < 0)
                                || (RunIndex >= Candidate.Runs.Count))
                            {
                                continue;
                            }
                            Int32[] Expanded = RemovedIndices
                                .Concat(Candidate.Runs[RunIndex].Cells
                                    .Select(Entry => Entry.Cell)
                                    .Where(Cell => EdgeCellIndices
                                        .ContainsKey(Cell))
                                    .Select(Cell => EdgeCellIndices[Cell]))
                                .Distinct()
                                .OrderBy(Index => Index)
                                .ToArray();
                            if ((Expanded.Length <= RemovedIndices.Length)
                                || (Expanded.Length
                                    > MaximumAdditionalOmissions))
                            {
                                continue;
                            }
                            String ExpandedKey = String.Join(",", Expanded);
                            if (PreferredRunRemovalKeys.Add(ExpandedKey))
                            {
                                ConflictExpansionSets.Add(Expanded);
                                Diagnostic?.Invoke(String.Format(
                                    CultureInfo.InvariantCulture,
                                    "whole_plan infeasible_run_omission_expand from={0} to={1} heading={2:F1} run={3} cells=[{4}]",
                                    RemovalKey,
                                    ExpandedKey,
                                    Candidate.HeadingDeg,
                                    RunIndex,
                                    String.Join(",", Expanded.Select(Index =>
                                        String.Format(
                                            CultureInfo.InvariantCulture,
                                            "{0}:{1}",
                                            EdgeCells[Index].Cell.Bx,
                                            EdgeCells[Index].Cell.By)))));
                            }
                        }
                        continue;
                    }
                    List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Omitted =
                        new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(
                            Candidate.OmittedCells);
                    Omitted.AddRange(RemovedIndices.Select(
                        Index => EdgeCells[Index]));
                    SelectedPlan = new CoveragePlanner.PlanResult(
                        Candidate.HeadingDeg,
                        Candidate.Runs,
                        Candidate.ConnectorDistanceM,
                        Candidate.AnchorDistanceM,
                        Candidate.Score,
                        Omitted,
                        Candidate.ShortRunOmittedCells);
                    SelectedSequence = Sequence;
                    Diagnostic?.Invoke(String.Format(
                        CultureInfo.InvariantCulture,
                        "whole_plan edge_cut_omission_detour_result removed={0} sets_tested={1} coverage_omitted={2} total_omitted={3}",
                        OmissionCount,
                        OmissionSets,
                        Candidate.OmittedCells.Count,
                        Omitted.Count));
                    return true;
                }
            }
            if (ConflictExpansionSets.Count > 0)
            {
                PreferredRunSubsetSets.AddRange(ConflictExpansionSets);
                ConflictExpansionSets.Clear();
            }
            Diagnostic?.Invoke(String.Format(
                CultureInfo.InvariantCulture,
                "whole_plan edge_cut_omission_tier removed={0} sets_tested={1} selected=False truncated={2}",
                OmissionCount,
                OmissionSets,
                OmissionSets >= MAXIMUM_OMISSION_SETS_PER_TIER));
        }
        SelectedPlan = PlanCoverage(
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(), Grid, BladeM);
        SelectedSequence = BuildSequence(SelectedPlan.Runs, Grid);
        return false;
    }

    /// <summary>
    /// Prioritizes whole boundary run fragments and connected corner components
    /// before arbitrary cell combinations of the same omission count.
    /// </summary>
    private static List<Int32[]> BuildPriorityEdgeRemovalSets
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> EdgeCells,
        Dictionary<(Int32 Bx, Int32 By), Int32> EdgeCellIndices,
        Grid Grid,
        Double BladeM,
        Int32 MaximumSize
        )
    {
        Dictionary<String, Int32[]> Sets =
            new Dictionary<String, Int32[]>(StringComparer.Ordinal);
        // Adds one unique, bounded edge-removal candidate to the search set.
        // CellsToRemove: Edge cells proposed for omission.
        void AddSet(IEnumerable<(Int32 Bx, Int32 By)> CellsToRemove)
        {
            Int32[] Indices = CellsToRemove
                .Where(Cell => EdgeCellIndices.ContainsKey(Cell))
                .Select(Cell => EdgeCellIndices[Cell])
                .Distinct()
                .OrderBy(Index => Index)
                .ToArray();
            if ((Indices.Length == 0) || (Indices.Length > MaximumSize)) return;
            Sets[String.Join(",", Indices)] = Indices;
        }
        foreach (CoveragePlanner.PlanResult Candidate in
            OrderedCoverageCandidates(Cells, Grid, BladeM))
        {
            foreach (CoveragePlanner.Run Run in Candidate.Runs)
            {
                AddSet(Run.Cells.Select(Entry => Entry.Cell));
            }
        }
        HashSet<(Int32 Bx, Int32 By)> Unvisited = EdgeCells
            .Select(Entry => Entry.Cell)
            .ToHashSet();
        while (Unvisited.Count > 0)
        {
            (Int32 Bx, Int32 By) Seed = Unvisited
                .OrderBy(Cell => Cell.Bx)
                .ThenBy(Cell => Cell.By)
                .First();
            Queue<(Int32 Bx, Int32 By)> Queue =
                new Queue<(Int32 Bx, Int32 By)>();
            List<(Int32 Bx, Int32 By)> Component =
                new List<(Int32 Bx, Int32 By)>();
            Queue.Enqueue(Seed);
            Unvisited.Remove(Seed);
            while (Queue.Count > 0)
            {
                (Int32 Bx, Int32 By) Cell = Queue.Dequeue();
                Component.Add(Cell);
                for (Int32 Dx = -1; Dx <= 1; Dx += 1)
                {
                    for (Int32 Dy = -1; Dy <= 1; Dy += 1)
                    {
                        if ((Dx == 0) && (Dy == 0)) continue;
                        (Int32 Bx, Int32 By) Neighbor =
                            (Cell.Bx + Dx, Cell.By + Dy);
                        if (Unvisited.Remove(Neighbor)) Queue.Enqueue(Neighbor);
                    }
                }
            }
            AddSet(Component);
        }
        return Sets.Values
            .OrderBy(Set => Set.Length)
            .ThenBy(Set => String.Join(",", Set), StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Enumerates lexicographic fixed-size index sets under a hard cap.</summary>
    private static IEnumerable<Int32[]> EnumerateIndexCombinations
        (
        Int32 ItemCount,
        Int32 SelectionCount,
        Int32 Limit
        )
    {
        if ((SelectionCount <= 0)
            || (SelectionCount > ItemCount)
            || (Limit <= 0))
        {
            yield break;
        }
        Int32[] Indices = Enumerable.Range(0, SelectionCount).ToArray();
        Int32 Produced = 0;
        while (Produced < Limit)
        {
            yield return (Int32[])Indices.Clone();
            Produced += 1;
            Int32 Position = SelectionCount - 1;
            while ((Position >= 0)
                && (Indices[Position] == ItemCount - SelectionCount + Position))
            {
                Position -= 1;
            }
            if (Position < 0) yield break;
            Indices[Position] += 1;
            for (Int32 Index = Position + 1;
                Index < SelectionCount;
                Index += 1)
            {
                Indices[Index] = Indices[Index - 1] + 1;
            }
        }
    }

    /// <summary>Plans and validates a fill after removing one fixed edge-cell set.</summary>
    private static Boolean TryBuildFillAfterOmissions
        (
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Removed,
        Grid Grid,
        Double BladeM,
        ConnectorPlanner.Pose Start,
        Boolean GradeReturn,
        out CoveragePlanner.PlanResult SelectedPlan,
        out RunSequencer.Result SelectedSequence
        )
    {
        List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Remaining =
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Cells);
        foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Removed)
        {
            if (!Remaining.Remove(Entry))
            {
                SelectedPlan = PlanCoverage(
                    new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(), Grid, BladeM);
                SelectedSequence = BuildSequence(SelectedPlan.Runs, Grid);
                return false;
            }
        }
        foreach (CoveragePlanner.PlanResult Candidate in
            MinimalOmissionCandidates(
                Remaining, Grid, BladeM, (Start.X, Start.Y), null))
        {
            RunSequencer.Result Sequence =
                BuildSequence(Candidate.Runs, Grid, Start, null);
            if (!Sequence.Success
                || !PoseConnectsToSequence(Start, Sequence, Grid)
                || (GradeReturn && !SupportsGradeReturn(Sequence, Grid)))
            {
                continue;
            }
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Omitted =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(
                    Candidate.OmittedCells);
            Omitted.AddRange(Removed);
            SelectedPlan = new CoveragePlanner.PlanResult(
                Candidate.HeadingDeg,
                Candidate.Runs,
                Candidate.ConnectorDistanceM,
                Candidate.AnchorDistanceM,
                Candidate.Score,
                Omitted,
                Candidate.ShortRunOmittedCells);
            SelectedSequence = Sequence;
            return true;
        }
        SelectedPlan = PlanCoverage(
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(), Grid, BladeM);
        SelectedSequence = BuildSequence(SelectedPlan.Runs, Grid);
        return false;
    }

    /// <summary>Computes polyline distance for lifecycle geometry summaries.</summary>
    private static Double PolylineDistance
        (
        List<(Double X, Double Y)> Points
        )
    {
        Double TotalM = 0.0;
        for (Int32 Index = 1; Index < Points.Count; Index += 1)
        {
            TotalM += Distance(Points[Index - 1], Points[Index]);
        }
        return TotalM;
    }

    /// <summary>
    /// Alternates exact connector-aware optimization of cut and fill run order and direction.
    /// </summary>
    private static (
        CoveragePlanner.PlanResult CutPlan,
        CoveragePlanner.PlanResult FillPlan) OptimizeCutAndFillSequence
        (
        CoveragePlanner.PlanResult CutPlan,
        CoveragePlanner.PlanResult FillPlan,
        Grid Grid
        )
    {
        List<CoveragePlanner.Run> CutRuns = CutPlan.Runs;
        List<CoveragePlanner.Run> FillRuns = FillPlan.Runs;
        for (Int32 Iteration = 0; Iteration < 2; Iteration += 1)
        {
            ConnectorPlanner.Pose? FillEntry = FillRuns.Count == 0
                ? null
                : StartPose(FillRuns[0], Grid);
            CutRuns = OptimizeRunSequence(CutRuns, null, FillEntry, Grid);
            ConnectorPlanner.Pose? CutExit = CutRuns.Count == 0
                ? null
                : EndPose(CutRuns[CutRuns.Count - 1], Grid);
            FillRuns = OptimizeRunSequence(FillRuns, CutExit, null, Grid);
        }

        return (
            RebuildPlan(CutPlan, CutRuns),
            RebuildPlan(FillPlan, FillRuns));
    }

    /// <summary>
    /// Solves the shortest strict-connector Hamiltonian path across both orientations of every run.
    /// </summary>
    private static List<CoveragePlanner.Run> OptimizeRunSequence
        (
        List<CoveragePlanner.Run> Runs,
        ConnectorPlanner.Pose? Start,
        ConnectorPlanner.Pose? End,
        Grid Grid
        )
    {
        RunSequencer.Result Sequence = RunSequencer.Optimize(
            Runs,
            Start,
            End,
            PlanningPreferredLineupM,
            PlanningMinimumRadiusM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
        return Sequence.Success
            ? Sequence.Runs.Select(Sequenced => Sequenced.Run).ToList()
            : Runs;
    }

    /// <summary>
    /// Creates the entry pose of a straight coverage run.
    /// </summary>
    private static ConnectorPlanner.Pose StartPose
        (
        CoveragePlanner.Run Run,
        Grid Grid
        )
    {
        RunSequencer.SequencedRun Prepared = RunSequencer.Prepare(
            Run,
            PlanningPreferredLineupM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
        return Prepared.EntryPose;
    }

    /// <summary>
    /// Creates the exit pose of a straight coverage run.
    /// </summary>
    private static ConnectorPlanner.Pose EndPose
        (
        CoveragePlanner.Run Run,
        Grid Grid
        )
    {
        RunSequencer.SequencedRun Prepared = RunSequencer.Prepare(
            Run,
            PlanningPreferredLineupM,
            Math.Min(Constants.HALF_SCALE, Grid.GridSizeM),
            Grid);
        return Prepared.ExitPose;
    }

    /// <summary>
    /// Rebuilds comparison metrics after connector-aware ordering.
    /// </summary>
    private static CoveragePlanner.PlanResult RebuildPlan
        (
        CoveragePlanner.PlanResult Original,
        List<CoveragePlanner.Run> Runs
        )
    {
        Double ConnectorDistanceM = 0.0;
        for (Int32 Index = 1; Index < Runs.Count; Index += 1)
        {
            ConnectorDistanceM += Distance(Runs[Index - 1].EndXy, Runs[Index].StartXy);
        }
        return new CoveragePlanner.PlanResult(
            Original.HeadingDeg,
            Runs,
            ConnectorDistanceM,
            Original.AnchorDistanceM,
            Original.Score,
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Original.OmittedCells),
            new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(
                Original.ShortRunOmittedCells));
    }

    /// <summary>
    /// Computes absolute heading change at one planar vertex.
    /// </summary>
    private static Double HeadingChangeDeg
        (
        (Double X, Double Y) A,
        (Double X, Double Y) B,
        (Double X, Double Y) C
        )
    {
        Double First = Math.Atan2(B.Y - A.Y, B.X - A.X);
        Double Second = Math.Atan2(C.Y - B.Y, C.X - B.X);
        Double Delta = Math.Abs((Second - First) * Constants.DEGREES_PER_HALF_TURN / Math.PI);
        return Delta > Constants.DEGREES_PER_HALF_TURN ? Constants.DEGREES_PER_TURN - Delta : Delta;
    }

    /// <summary>
    /// Computes compass bearing in degrees.
    /// </summary>
    private static Double BearingDeg
        (
        (Double X, Double Y) A,
        (Double X, Double Y) B
        )
    {
        Double HeadingDeg = Math.Atan2(B.X - A.X, B.Y - A.Y) * Constants.DEGREES_PER_HALF_TURN / Math.PI;
        return (HeadingDeg + Constants.DEGREES_PER_TURN) % Constants.DEGREES_PER_TURN;
    }

    /// <summary>
    /// Computes planar distance in metres.
    /// </summary>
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
}
}

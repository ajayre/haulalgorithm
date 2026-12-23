using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

namespace HaulBuilder
{
    /// <summary>
    /// Production end-to-end in-memory haul-planning pipeline.
    /// </summary>
    public sealed class HaulBuilderEngine
    {
        private const Double M2_PER_ACRE = 4046.8564224;
        private const Double METERS_PER_YARD = 0.9144;
        private const Double METERS_PER_MILE = Constants.METERS_PER_MILE;

        /// <summary>
        /// Executes a full haul-planning run and returns typed in-memory results.
        /// </summary>
        /// <param name="Options">Validated production planning options.</param>
        /// <param name="GuidanceProgress">Optional guidance-build progress reporter.</param>
        /// <param name="CancellationToken">Cancellation token observed during guidance construction.</param>
        /// <returns>Structured pipeline outputs and render payloads.</returns>
        /// <exception cref="ArgumentNullException">Thrown when options is null.</exception>
        /// <exception cref="ArgumentException">Thrown when required options are invalid.</exception>
        /// <exception cref="OperationCanceledException">Thrown when guidance construction is cancelled.</exception>
        /// <exception cref="IOException">Thrown when a requested debug trace file could not be written.</exception>
        public HaulBuilderResult Run
            (
            HaulBuilderOptions Options,
            IProgress<GuidanceBuildProgress>? GuidanceProgress = null,
            CancellationToken CancellationToken = default
            )
        {
            // Options are copied so later caller mutations cannot alter an already produced result.
            if (Options is null) throw new ArgumentNullException(nameof(Options));
            if (String.IsNullOrWhiteSpace(Options.AgdPath)) throw new ArgumentException("AGD path is required.", nameof(Options));
            if (!File.Exists(Options.AgdPath)) throw new ArgumentException($"AGD file not found: {Options.AgdPath}", nameof(Options));
            ValidateOptions(Options);

            HaulBuilderOptions Opt = CloneOptions(Options);
            // The preset fills only the options the caller left unset. The caller's object stays as passed.
            PlanProfilePresets.Apply(Opt);
            // Designer stores a millimetre depth by showing it in inches at five
            // decimal places and converting back. 61 mm comes back as 60.999878.
            // The copy is what the search reads, so the caller's object stays as passed.
            CanonicalizeEntryDepths(Opt);
            HaulBuilderResult Result = new HaulBuilderResult
            {
                Options = Opt,
            };

            Interlocked.Increment(ref _ActiveRunCount);
            LeaveFieldMeasure.Begin();
            Stopwatch TraceClock = Stopwatch.StartNew();
            Exception? TraceFailure = null;
            try
            {
                // Ambient minimum length aligns compact preflight with guidance.
                using (CoveragePlanner.PushMinimumWorkLength(
                    Opt.ResolveMinimumWorkLengthM()))
                using (LeaveField.Push(Opt.AllowLeaveField))
                using (SmallLoadRules.Push(Opt))
                {
                    // The same permission covers route retreat and the Dubins connectors.
                    return RunCore(
                        Opt,
                        Result,
                        GuidanceProgress == null ? null : new ForwardOnlyProgress(GuidanceProgress),
                        CancellationToken);
                }
            }
            catch (Exception Ex)
            {
                // The trace still has to record a failed plan, so the exception is kept for the file.
                TraceFailure = Ex;
                throw;
            }
            finally
            {
                TraceClock.Stop();
                try
                {
                    // These figures are not read by the search. On a run that throws
                    // before bowl close, the fingerprint is the haul list at the throw.
                    PlanFingerprint.Attach(Result);
                    EndSurfaceReport.Attach(Result);
                    if (!String.IsNullOrWhiteSpace(Opt.PredictedSurfaceAgdPath))
                    {
                        EndSurfaceReport.WriteAgd(Result, Opt.PredictedSurfaceAgdPath);
                    }
                }
                catch (Exception ReportError)
                {
                    Result.Messages.Add(
                        "Plan report was not built: "
                        + ReportError.GetType().Name
                        + ": "
                        + ReportError.Message);
                }

                if (Opt.EnableDebugTrace)
                {
                    try
                    {
                        DebugTrace.Write(Opt, Result, TraceFailure, TraceClock.Elapsed);
                    }
                    catch (Exception WriteError)
                    {
                        // A failed plan keeps its original exception. A finished plan must not
                        // look successful when the requested trace file was not written.
                        if (TraceFailure == null)
                        {
                            throw new IOException(
                                "Debug trace was not written to " + Opt.DebugTracePath + ".",
                                WriteError);
                        }
                    }
                }

                // The connector caches are keyed by grid objects that this run
                // created, so no other run can use an entry. Release them when the
                // last active run ends; a run still in flight only loses memoized
                // results, which it recomputes with the same values.
                if (Interlocked.Decrement(ref _ActiveRunCount) == 0)
                {
                    TransitPlanner.ReleaseCaches();
                }
            }
        }

        /// <summary>Number of <see cref="Run"/> calls executing in this process.</summary>
        static private Int32 _ActiveRunCount;

        /// <summary>
        /// Factor that turns a ratio into a percentage, for warning text.
        /// </summary>
        private const Double PERCENT_PER_UNIT = 100.0;

        /// <summary>
        /// Executes the validated haul-planning pipeline under an ambient work-length scope.
        /// </summary>
        /// <param name="Opt">Cloned production options.</param>
        /// <param name="Result">Result object being populated.</param>
        /// <param name="GuidanceProgress">Optional guidance progress reporter.</param>
        /// <param name="CancellationToken">Cancellation token for guidance.</param>
        /// <returns>Completed pipeline result.</returns>
        private HaulBuilderResult RunCore
            (
            HaulBuilderOptions Opt,
            HaulBuilderResult Result,
            IProgress<GuidanceBuildProgress>? GuidanceProgress,
            CancellationToken CancellationToken
            )
        {
            AgdField Field = Agd.Parse(Opt.AgdPath);
            // Intent: the parser writes this warning to the console only, where a
            // caller with no console never sees it.
            if (Field.Skipped > 0)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "WARNING: Skipped {0} unusable AGD rows (missing/zero/short).",
                    Field.Skipped));
            }
            Grid Grid = GridMath.BuildGrid(Field, Opt.GridSizeFt, Opt.SwellFactor, Opt.CutFillRatio, Opt.MaxDepthMm);
            Result.Field = Field;
            Result.Grid = Grid;
            // The relative road surface does not depend on the field fit, so the
            // extra fill is reserved before flow and the early target leaves it unbuilt.
            RoadPadSurface? Roads = BeginRoads(Result, Grid, Field, Opt);
            // Road cells stay on the finish tolerance. Open field uses the grade band when it is on.
            GradeWork.BindRoadTolerance(Grid, Roads, Opt.ToleranceMm / Constants.MILLIMETERS_PER_METER);
            if ((Opt.MinTripLoadPct > 0.0) || Opt.ResidueSweep)
            {
                // The floor keeps a short haul that still misses the road tolerance.
                // With the band off the search does not read this mask.
                GradeWork.MarkRoadCells(
                    Grid,
                    Roads,
                    Opt.ToleranceMm / Constants.MILLIMETERS_PER_METER);
            }

            ObstacleField Obstacles = ResolveExclusions(Result, Field, Grid, Opt);
            Double BalanceThreshold = Obstacles.Active ? Double.PositiveInfinity : Balance.DEFAULT_IMBALANCE_THRESHOLD;
            BalanceResult BalanceResult = Balance.Compute(Grid, "check", BalanceThreshold);
            Result.Balance = BalanceResult;
            // Intent: same test and same wording as the console warning in
            // Balance.Compute, so both report the same imbalance.
            if (BalanceResult.RelativeImbalance > BalanceThreshold)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "WARNING: cut/fill imbalance {0:0.0}% exceeds {1:0.0}% (supply={2:0.0} BCY, demand={3:0.0} BCY)",
                    BalanceResult.RelativeImbalance * PERCENT_PER_UNIT,
                    BalanceThreshold * PERCENT_PER_UNIT,
                    BalanceResult.TotalSupplyBcy,
                    BalanceResult.TotalDemandBcy));
            }

            FlowField Flow = FlowFieldSolver.Compute(Grid, "poisson");
            Result.Flow = Flow;
            Result.PngBytesByName["main"] = Render.RenderPng(
                Grid, Flow, HaulSettingConstants.PixelsPerCell, HaulSettingConstants.FlowArrowStrideCells);

            if (Opt.SkipHaulPlan)
            {
                if (Roads != null)
                {
                    PublishRoadDesign(Result, Grid, Flow, Roads, Opt);
                }

                Result.Messages.Add("Planning stages skipped because SkipHaulPlan was set.");
                return Result;
            }

            // The ribbon takes each heading from the flow. The reported axis stays north-south.
            Double HeadingDeg = 0.0;
            Double ScraperBcy = (Opt.ScraperCapacityLcy / Opt.SwellFactor);
            // Captured before consolidation can move boundary cells into other loads.
            HashSet<(Int32 Bx, Int32 By)> EdgeCutCells =
                new HashSet<(Int32 Bx, Int32 By)>();
            HashSet<(Int32 Bx, Int32 By)> EdgeFillCells =
                new HashSet<(Int32 Bx, Int32 By)>();

            PassResult PassResult;
            {
                HaulWorkLedger Ledger = HaulWorkLedger.Build(
                    Grid, Opt.ToleranceMm);
                if (Roads != null)
                {
                    // Pan surplus stays ordinary cut. The coverage does not fill the pan; the correcting close does.
                    Ledger = Ledger.ReleaseRoadStage(Roads.PanM, Roads.StageCutM);
                }

                FlowRibbonSearch.BeforeCorrectingStage? PlaceRoad = null;
                FlowRibbonSearch.BeforeCorrectingStage? CloseReserve = null;
                if (Roads != null)
                {
                    RoadPadSurface RoadSurface = Roads;
                    PlaceRoad = (Passes, CutLeft, FillLeft, RoadLedger) =>
                        PlaceRoadBeforeCorrecting(
                            Grid,
                            RoadSurface,
                            Opt,
                            Passes,
                            CutLeft,
                            FillLeft,
                            RoadLedger);
                    CloseReserve = (Passes, CutLeft, FillLeft, RoadLedger) =>
                        RoadPadBuild.CloseUnusedReserve(Grid, RoadSurface, Passes, RoadLedger, Opt);
                }

                HaulOptimizationResult Optimized =
                    FlowRibbonSearch.Optimize(
                        Grid,
                        Flow,
                        Ledger,
                        HaulLaneBuilder.LaneAxis.UserHeading,
                        ScraperBcy,
                        true,
                        Obstacles,
                        false,
                        Opt.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
                        Opt.MinimumTurningDiameterFt,
                        HaulSettingConstants.ClusterModeAverageWindow,
                        Opt.Optimization.ClusterModeLoadFraction,
                        Clock: new TimeParams(
                            Opt.CutSpeedMph,
                            Opt.LoadedTravelSpeedMph,
                            Opt.FillSpeedMph,
                            Opt.UnloadedTravelSpeedMph,
                            Opt.AccelerationTimeS,
                            Opt.DecelerationTimeS,
                            Opt.FieldEfficiency,
                            Opt.TurnSpeedMph),
                        BeforeCorrecting: PlaceRoad,
                        AfterCorrecting: CloseReserve,
                        CostBaselineTrips: Opt.Optimization.ScaleCostBaseline
                            ? FinishStop.CostBaselineTrips(Ledger.TotalCutBcy, ScraperBcy)
                            : 0);
                List<Pass> OptimizedPasses = Optimized.PassResult.Passes;
                Result.Messages.Add(CutPieceMarkMessage("after flow", OptimizedPasses));
                HaulPairDistanceRefiner.Result? PairRefinement = null;
                // A ribbon already hauls along the flow. Swapping its fill for a
                // nearer centroid would send the soil off that streamline.
                Boolean FlowRibbons = OptimizedPasses.Exists(Pass => Pass.RibbonOrder);
                if (!FlowRibbons && (HaulSettingConstants.PairRefinementRounds > 0))
                {
                    PairRefinement = HaulPairDistanceRefiner.Refine(
                        OptimizedPasses,
                        Grid,
                        HaulSettingConstants.PairRefinementRounds,
                        HaulPairDistanceRefiner.PairMetric.Centroid,
                        Seed: 0,
                        Obstacles: Obstacles);
                    OptimizedPasses = PairRefinement.Passes;
                }
                HaulResidualEdgeCompleter.Result? EdgeCompletion = null;
                // The search has left hauling. The residual flow pass would
                // scrape the dirt clusters or correcting leave.
                if (!Optimized.EnteredClusterMode)
                {
                EdgeCompletion = HaulResidualEdgeCompleter.Complete(
                        OptimizedPasses,
                        Grid,
                        Flow,
                        Ledger,
                        HaulLaneBuilder.LaneAxis.UserHeading,
                        ScraperBcy,
                        HaulSettingConstants.PairRefinementRounds,
                        HaulPairDistanceRefiner.PairMetric.Centroid,
                        Opt.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
                        GradeReturn: true,
                        Obstacles,
                        Opt.MinimumTurningDiameterFt);
                foreach (Pass EdgePass in EdgeCompletion.Passes)
                {
                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry
                        in EdgePass.CutCells)
                    {
                        EdgeCutCells.Add(Entry.Cell);
                    }
                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry
                        in EdgePass.FillCells)
                    {
                        EdgeFillCells.Add(Entry.Cell);
                    }
                }
                OptimizedPasses = OptimizedPasses
                    .Concat(EdgeCompletion.Passes)
                    .ToList();
                }
                HaulRouteConsolidationOptimizer.Result? RouteConsolidation = null;
                // Consolidation rebuilds passes as unordered cell groups. That
                // throws away the ribbon and the guidance falls back to lanes.
                Boolean FlowRibbonsForConsolidation =
                    OptimizedPasses.Exists(Pass => Pass.RibbonOrder);
                if (HaulSettingConstants.EnableRouteConsolidation
                    && !FlowRibbonsForConsolidation)
                {
                    RouteConsolidation =
                        HaulRouteConsolidationOptimizer.Optimize(
                            OptimizedPasses,
                            Grid,
                            ScraperBcy,
                            Grid.MaxDepthMm / Constants.MILLIMETERS_PER_METER,
                            Opt.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
                            GradeReturn: true,
                            HaulSettingConstants.RouteConsolidationGroupSize,
                            HaulSettingConstants.RouteConsolidationMaximumCycles,
                            Obstacles);
                    OptimizedPasses = RouteConsolidation.Passes;
                    Result.HaulRouteConsolidation = RouteConsolidation;
                }
                // A loose cell is ground the drawn lanes missed. Adding it to a lane that
                // only passes beside it would pay for soil the blade never touches.
                // Short flow, thin-cut, and cluster trips are one pool, packed out to a carry load.
                Int32 PassCountBeforePack = OptimizedPasses.Count;
                Double ReachM = SmallLoadRules.ReachMetres(
                    Opt.Optimization.MultiPassReachFt,
                    Opt.MinimumTurningDiameterFt);
                List<Pass> PackedPasses = LeftoverPacker.PackPasses(
                    OptimizedPasses,
                    Grid,
                    ScraperBcy,
                    ReachM,
                    Opt.Optimization.PackingMinLoadPct);
                Boolean DidPack = !Object.ReferenceEquals(PackedPasses, OptimizedPasses);
                OptimizedPasses = PackedPasses;
                if (DidPack)
                {
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Leftover packing built {0} loads from short flow, thin-cut, and cluster trips (was {1}).",
                        OptimizedPasses.Count,
                        PassCountBeforePack));
                }
                if ((PairRefinement != null)
                    || (EdgeCompletion != null)
                    || (RouteConsolidation != null)
                    || DidPack)
                {
                    IReadOnlyList<HaulDeferredWork> Deferred =
                        PreserveExistingDeferredReasons(
                            Ledger.BuildDeferredWork(
                                OptimizedPasses,
                                "OPTIMIZER_UNASSIGNED"),
                            Optimized.DeferredWork);
                    Double UnmatchedCutBcy = Deferred
                        .Where(Entry =>
                            Entry.Kind == HaulLaneBuilder.WorkKind.Cut)
                        .Sum(Entry => Entry.VolumeBcy);
                    Double UnmatchedFillBcy = Deferred
                        .Where(Entry =>
                            Entry.Kind == HaulLaneBuilder.WorkKind.Fill)
                        .Sum(Entry => Entry.VolumeBcy);
                    HaulPlanValidation Validation = Ledger.ValidateComplete(
                        OptimizedPasses,
                        ScraperBcy,
                        Grid.MaxDepthMm / Constants.MILLIMETERS_PER_METER,
                        AllowDeferredWork: Deferred.Count > 0);
                    HaulOptimizationResult PreviousOptimized = Optimized;
                    Optimized = new HaulOptimizationResult(
                        new PassResult(
                            OptimizedPasses,
                            PreviousOptimized.PassResult.Rounds,
                            UnmatchedCutBcy,
                            UnmatchedFillBcy),
                        Optimized.Axis,
                        Optimized.CutLaneCount,
                        Optimized.FillLaneCount,
                        OptimizedPasses.Sum(Pass => Pass.LoadBcy),
                        UnmatchedCutBcy,
                        UnmatchedFillBcy,
                        Deferred,
                        Validation,
                        PairRefinement?.Swaps ?? 0,
                        PairRefinement?.BeforeM ?? 0.0,
                        PairRefinement?.AfterM ?? 0.0,
                        0,
                        0,
                        EdgeCompletion?.Passes.Count ?? 0,
                        EdgeCompletion?.OmittedCycles ?? 0);
                    Optimized.CopyClusterModeFrom(PreviousOptimized);
                }
                if (!Optimized.Validation.Success)
                {
                    throw new InvalidOperationException(
                        "Optimized haul allocation failed ledger validation: "
                        + String.Join("; ", Optimized.Validation.Issues.Take(10)));
                }
                Result.HaulOptimization = Optimized;
                PassResult = Optimized.PassResult;
                Result.DeferredWorkSummary = HaulDeferredWorkSummary.Create(
                    Ledger.TotalCutBcy,
                    Ledger.TotalFillBcy,
                    Optimized.UnmatchedCutBcy,
                    Optimized.UnmatchedFillBcy,
                    Optimized.DeferredWork);
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Global haul optimization generated {0} cycles with {1:F3} BCY cut and {2:F3} BCY fill explicitly deferred.",
                    PassResult.Passes.Count,
                    Optimized.UnmatchedCutBcy,
                    Optimized.UnmatchedFillBcy));
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Automatic haul omits {0:F3} BCY of balanced work for manual cleanup ({1:F4}% of required fill); the remaining {2:F3} BCY deferred cut is material surplus.",
                    Result.DeferredWorkSummary.ManualCleanupBcy,
                    Result.DeferredWorkSummary.ManualCleanupPercentOfRequiredFill,
                    Result.DeferredWorkSummary.MaterialSurplusCutBcy));
                if (EdgeCompletion != null)
                {
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Residual edge completion retained {0} of {1} generated cycles and left {2} compact-infeasible cycles for manual cleanup.",
                        EdgeCompletion.Passes.Count,
                        EdgeCompletion.GeneratedCycles,
                        EdgeCompletion.OmittedCycles));
                }
                if (Optimized.PairRefinementSwaps > 0)
                {
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Equal-load pair refinement accepted {0} swaps and reduced its geometry proxy from {1:F1} m to {2:F1} m.",
                        Optimized.PairRefinementSwaps,
                        Optimized.PairRefinementBeforeM,
                        Optimized.PairRefinementAfterM));
                }
                if ((RouteConsolidation != null)
                    && (RouteConsolidation.RemovedCycles > 0))
                {
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Capacity-flexible consolidation removed {0} cycles in {1} attempts and reduced accepted compact-guidance distance from {2:F1} m to {3:F1} m.",
                        RouteConsolidation.RemovedCycles,
                        RouteConsolidation.CandidateAttempts,
                        RouteConsolidation.BeforeGuidanceM,
                        RouteConsolidation.AfterGuidanceM));
                }
                if (Optimized.CompactOmittedCycles > 0)
                {
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Compact guidance preflight explicitly deferred {0} of {1} failing cycles for later analysis.",
                        Optimized.CompactOmittedCycles,
                        Optimized.CompactPreflightFailures));
                }
            }
            Result.PassResult = PassResult;

            Int32 ActiveReorderWindow = Opt.Optimization.RouteReorderWindow;
            Route Route;
            if (Opt.Optimization.EnableEarlyFullStripBanding)
            {
                HaulRouteBanding.Result Banded = BandProductionRoute(
                    PassResult.Passes,
                    EdgeCutCells,
                    EdgeFillCells,
                    Opt,
                    Obstacles);
                Route = Banded.Route;
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Early full-strip banding ordered {0} one-strip interior route(s), then {1} other interior route(s), then {2} field-edge route(s), then {3} scrap route(s).",
                    Banded.FullStripCount,
                    Banded.OtherInteriorCount,
                    Banded.EdgeCount,
                    Banded.ScrapCount));
            }
            else
            {
                Route = Routing.SequencePasses(
                    PassResult.Passes,
                    1500,
                    GradeReturn: true,
                    DirectionAware: true,
                    Opt.UnloadedTravelSpeedMph,
                    Opt.TurnSpeedMph,
                    Opt.MinimumTurningDiameterFt,
                    Obstacles,
                    StartCandidateCount: 8,
                    OrderByDistance: Opt.Optimization.OptimizeRouteOrderByDistance);
                if (ActiveReorderWindow > 0)
                {
                    Routing.RefineRouteOrder(
                        Route,
                        ActiveReorderWindow,
                        GradeReturn: true,
                        DirectionAware: true,
                        Opt.UnloadedTravelSpeedMph,
                        Opt.TurnSpeedMph,
                        Opt.MinimumTurningDiameterFt,
                        12,
                        Obstacles,
                        OrderByDistance: Opt.Optimization.OptimizeRouteOrderByDistance);
                }
            }
            Route = DigOrder.Apply(
                Route,
                PassResult.Passes,
                Grid.MaxDepthMm / Constants.MILLIMETERS_PER_METER,
                Obstacles);
            Result.Messages.Add(Opt.Optimization.OptimizeRouteOrderByDistance
                ? "Route order scored by distance (empty hop plus turn arc)."
                : "Route order scored by transition time.");
            Result.Route = Route;

            GuidancePlanner.BuildResult? PrecomputedGuidancePlan = null;

            if (Opt.Ponding.Audit || Opt.Ponding.Optimize)
            {
                Result.Ponding = Ponding.Run(
                    Grid,
                    PassResult.Passes,
                    Route,
                    Opt.Ponding,
                    Opt.UnloadedTravelSpeedMph,
                    Opt.TurnSpeedMph,
                    Opt.MinimumTurningDiameterFt,
                    Obstacles,
                    ActiveReorderWindow > 0 ? ActiveReorderWindow : 50);
                PondingRunResult PondingResult = Result.Ponding;
                PondingAuditResult? FinalAudit = PondingResult.FinalAudit;
                if (FinalAudit != null && PondingResult.Outlets != null)
                {
                    Result.CsvTextByName["ponding"] = Ponding.BuildCsv(
                        FinalAudit, PondingResult.Outlets.Count);
                    if (PondingResult.Before != null
                        && PondingResult.After != null
                        && !ReferenceEquals(PondingResult.Before, PondingResult.After))
                        Result.CsvTextByName["ponding_before"] = Ponding.BuildCsv(
                            PondingResult.Before, PondingResult.Outlets.Count);
                    if (Opt.Ponding.IncludeMap)
                        Result.PngBytesByName["ponding"] =
                            Ponding.RenderWorstCheckpointPng(
                                Grid, PondingResult.Outlets,
                                FinalAudit.WorstCheckpoint,
                                Opt.Ponding.MapPixelsPerCell);
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Ponding summary ({0}): penalty={1:F6}->{2:F6}, peak={3:F2} BCY at pass {4}, mean_avg_depth={5:F6} m, max_depth={6:F3} m, outlets={7}, T={8:F1}->{9:F1} s, relocations={10}, analyser_failures={11}, weight={12:F1}.",
                        Opt.Ponding.ObjectiveMode,
                        PondingResult.Before?.Penalty ?? FinalAudit.Penalty,
                        FinalAudit.Penalty,
                        FinalAudit.PeakVolumeBcy,
                        FinalAudit.WorstCheckpoint.PassIndex,
                        FinalAudit.MeanAveragePondDepthM,
                        FinalAudit.WorstCheckpoint.Metrics.MaxPondDepthM,
                        PondingResult.Outlets.Count,
                        PondingResult.TransitionCostBeforeS,
                        PondingResult.TransitionCostAfterS,
                        PondingResult.RelocationsAccepted,
                        FinalAudit.AnalyserFailures,
                        Opt.Ponding.Weight));
                }
                Result.Messages.AddRange(PondingResult.Warnings);
                if (Opt.Ponding.Optimize)
                    PrecomputedGuidancePlan = null;
            }

            BuildZoneSequence(Result, Grid, Field, Route, Opt);
            BuildPairs(Result, Grid, Field, Route, Opt);
            // Pivot positions must exist before guidance so the final lifecycle can
            // route around the held arm for each executed haul route.
            BuildPivot(Result, Grid, Route, Obstacles, Opt);
            if ((Opt.MinTripLoadPct > 0.0) || Opt.ResidueSweep)
            {
                // The floor runs after top-up packing. Turning it on does not change how a short trip is filled.
                PublishFloor.Outcome Early = PublishFloor.Apply(
                    Route.OrderedPasses,
                    null,
                    Grid,
                    Opt);
                if (Early.Changed)
                {
                    Route.Order = Enumerable.Range(0, Route.OrderedPasses.Count).ToList();
                    PrecomputedGuidancePlan = null;
                    if ((PassResult != null)
                        && !ReferenceEquals(PassResult.Passes, Route.OrderedPasses))
                    {
                        // Timing and the road insert read this list. It has to be the hauls still published.
                        PassResult = new PassResult(
                            new List<Pass>(Route.OrderedPasses),
                            PassResult.Rounds,
                            PassResult.UnmatchedCutBcy,
                            PassResult.UnmatchedFillBcy);
                        Result.PassResult = PassResult;
                    }

                    NotePublishFloor(Result, Early, "before guidance");
                }
            }

            if (Opt.SkipGuidance)
            {
                Result.Messages.Add(
                    "Exact production guidance skipped because SkipGuidance was set; "
                    + "metrics use TimeModel estimates until guidance is built.");
            }
            else
            {
                BuildGuidance(
                    Result,
                    Grid,
                    Field,
                    Route,
                    Obstacles,
                    HeadingDeg,
                    Opt,
                    PrecomputedGuidancePlan,
                    GuidanceProgress,
                    CancellationToken,
                    Roads);
            }

            if (Roads != null)
            {
                // Field guidance has already run. FinishRoads inserts the road and pad
                // trips ahead of correcting, moves the later hauls' numbers past them,
                // and copies the road courses onto the guidance.
                FinishRoads(Result, Grid, Flow, Roads, Opt, PassResult, Route);
            }

            // The guidance numbers now follow the published route.
            Dictionary<Pass, Int32> GuidedRouteNumber = GuidedNumbers(Result.Route);

            // Balance before the clock so hours are for routes that end empty.
            // The cycle check reads the closed bowls, which is the published plan.
            PublishRouteSoilBalance(Result, Grid, GuidedRouteNumber);
            BuildTimingAndMetrics(Result, Grid, PassResult, Route, HeadingDeg, Opt);
            BuildAnimations(Result, Grid, Route, Opt);
            // Found order, not the drive tour. The routes are where hauling
            // handed off to clusters, where clusters handed off to thin-cut,
            // and where thin-cut handed off to correcting.
            if (Result.HaulOptimization != null)
            {
                Result.State = Result.HaulOptimization.State;
                Result.ClusterModeStartsAtRoute = Result.HaulOptimization.ClusterModeStartsAtRoute;
                Result.ThinCutStartsAtRoute = Result.HaulOptimization.ThinCutStartsAtRoute;
                Result.CorrectingStartsAtRoute = Result.HaulOptimization.CorrectingStartsAtRoute;
                Result.CeilingCutLeftBcy = Result.HaulOptimization.CeilingCutLeftBcy;
                Result.CeilingFillLeftBcy = Result.HaulOptimization.CeilingFillLeftBcy;
                Result.StoppedOnCeiling = Result.HaulOptimization.StoppedOnCeiling;
            }

            if (SmallLoadRules.UnpublishedHauls > 0)
            {
                // The guidance repack can build a haul after the floor has already run.
                Result.UnpublishedHaulCount += SmallLoadRules.UnpublishedHauls;
                Result.UnpublishedLoadBcy += SmallLoadRules.UnpublishedBcy;
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Minimum load {0:P0} left {1} repacked hauls unpublished ({2:F3} BCY). Their cells stay on the grid.",
                    Opt.MinTripLoadPct,
                    SmallLoadRules.UnpublishedHauls,
                    SmallLoadRules.UnpublishedBcy));
            }

            // The lifecycle is already built. This only reads it.
            BladeUpMeasure.Attach(Result);
            Result.PiecesDeclinedByCap = SmallLoadRules.PiecesDeclined;
            Result.UnrecordedCutBcy = SmallLoadRules.UnrecordedCutBcy;
            Result.UnrecordedFillBcy = SmallLoadRules.UnrecordedFillBcy;
            Result.GuidedCutBcy = SmallLoadRules.GuidedCutBcy;
            if (Opt.MaxBladeUpTransitM > 0.0)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Blade-up cap {0:F0} m. Longest single driven gap {1:F1} m, longest per-haul total {2:F1} m, total driven blade-up {3:F1} m. Pieces declined {4}.",
                    Opt.MaxBladeUpTransitM,
                    Result.BladeUpMaxM,
                    Result.BladeUpHaulMaxM,
                    Result.BladeUpTotalM,
                    Result.PiecesDeclinedByCap));
            }

            AddDragPass(Result, Grid, Roads, Opt);
            return Result;
        }

        /// <summary>
        /// Empties every published route's bowl and warns where cut still does not match spread.
        /// Tests throw. Designer keeps the plan and shows the warning.
        /// </summary>
        /// <param name="Result">Run that receives the warning list.</param>
        /// <param name="Grid">Field grid for the bank-volume conversion.</param>
        /// <param name="GuidedRouteNumber">
        /// Guidance route number of each haul on the published route.
        /// The cycle check uses it to pair a haul with its own path.
        /// </param>
        private static void PublishRouteSoilBalance
            (
            HaulBuilderResult Result,
            Grid Grid,
            Dictionary<Pass, Int32> GuidedRouteNumber
            )
        {
            if ((Result.Route == null) || (Result.Route.OrderedPasses == null))
            {
                Result.RouteBalanceIssues = new List<RouteSoilIssue>();
                return;
            }

            RouteSoilBalance.CloseBowls(Result.Route.OrderedPasses, Grid);
            Result.Route.Order = Enumerable.Range(
                0, Result.Route.OrderedPasses.Count).ToList();
            if ((Result.PassResult != null)
                && !ReferenceEquals(Result.PassResult.Passes, Result.Route.OrderedPasses))
            {
                Result.PassResult.Passes.Clear();
                Result.PassResult.Passes.AddRange(Result.Route.OrderedPasses);
            }

            List<RouteSoilIssue> Issues = RouteSoilBalance.Check(
                Result.Route.OrderedPasses, Grid);
            Result.RouteBalanceIssues = Issues;
            foreach (RouteSoilIssue Issue in Issues)
            {
                Result.Messages.Add(Issue.Warning);
            }

            Double BowlBcy = 0.0;
            if ((Result.Options != null) && (Result.Options.SwellFactor > 0.0))
            {
                BowlBcy = Result.Options.ScraperCapacityLcy / Result.Options.SwellFactor;
            }

            List<RouteSoilIssue> Tiny = RouteSoilBalance.FindTinyLoads(
                Result.Route.OrderedPasses,
                Grid,
                BowlBcy);
            Result.TinyLoadIssues = Tiny;
            foreach (RouteSoilIssue Issue in Tiny)
            {
                Result.Messages.Add(Issue.Warning);
            }

            if (RouteSoilBalance.ThrowOnImbalance && (Issues.Count > 0))
            {
                throw new InvalidOperationException(
                    String.Join("; ", Issues.ConvertAll(Issue => Issue.Warning)));
            }

            // CloseBowls has already shaved or extended the published cells.
            // Checking before that reported hauls the published plan had already balanced.
            PublishCycleCheck(Result, GuidedRouteNumber);
        }

        /// <summary>
        /// Keeps progress moving forward across a whole run. Guidance is built again after a
        /// haul is handed to finishing, and that second build starts from zero.
        /// </summary>
        private sealed class ForwardOnlyProgress : IProgress<GuidanceBuildProgress>
        {
            private readonly IProgress<GuidanceBuildProgress> Target;
            private readonly Object Gate = new Object();
            private Double LastPercent;

            /// <summary>Wraps the caller's progress sink.</summary>
            /// <param name="Target">Underlying progress sink.</param>
            public ForwardOnlyProgress(IProgress<GuidanceBuildProgress> Target)
            {
                this.Target = Target;
            }

            /// <summary>Passes a snapshot on unless it is behind the last one.</summary>
            /// <param name="Value">Progress snapshot.</param>
            public void Report(GuidanceBuildProgress Value)
            {
                lock (Gate)
                {
                    if (Value.PercentComplete < LastPercent) return;
                    LastPercent = Value.PercentComplete;
                    // Inside the lock, or two threads can hand their snapshots on in the wrong order.
                    Target.Report(Value);
                }
            }
        }

        /// <summary>Ensures guidance progress percentages never move backward.</summary>
        private sealed class MonotonicGuidanceProgress
        {
            private readonly IProgress<GuidanceBuildProgress> Target;
            private readonly Object Gate = new Object();
            private Double LastPercent;

            /// <summary>Initializes one monotonic guidance progress adapter.</summary>
            /// <param name="Target">Underlying progress sink.</param>
            public MonotonicGuidanceProgress
                (
                IProgress<GuidanceBuildProgress> Target
                )
            {
                this.Target = Target;
            }

            /// <summary>Reports one planner phase when it advances overall progress.</summary>
            /// <param name="Phase">Planner phase label.</param>
            /// <param name="Completed">Completed units in the active phase.</param>
            /// <param name="Total">Total units in the active phase.</param>
            public void Report
                (
                String Phase,
                Int32 Completed,
                Int32 Total
                )
            {
                GuidanceBuildProgress Snapshot =
                    GuidanceBuildProgress.FromPlannerPhase(
                        Phase, Completed, Total);
                lock (Gate)
                {
                    if (Snapshot.PercentComplete < LastPercent)
                    {
                        return;
                    }
                    LastPercent = Snapshot.PercentComplete;
                }
                Target.Report(Snapshot);
            }
        }

        /// <summary>Rebinds allocation diagnostics to a transactionally promoted pass set.</summary>
        private static void ReplaceOptimizationPassResult(
            HaulBuilderResult Result,
            PassResult PassResult)
        {
            if (Result.HaulOptimization == null) return;
            HaulOptimizationResult Previous = Result.HaulOptimization;
            Result.HaulOptimization = new HaulOptimizationResult(
                PassResult,
                Previous.Axis,
                Previous.CutLaneCount,
                Previous.FillLaneCount,
                Previous.TotalAssignedBcy,
                Previous.UnmatchedCutBcy,
                Previous.UnmatchedFillBcy,
                Previous.DeferredWork,
                Previous.Validation,
                Previous.PairRefinementSwaps,
                Previous.PairRefinementBeforeM,
                Previous.PairRefinementAfterM,
                Previous.CompactPreflightFailures,
                Previous.CompactOmittedCycles,
                Previous.EdgeCompletionCycles,
                Previous.EdgeOmittedCycles);
            Result.HaulOptimization.CopyClusterModeFrom(Previous);
        }

        /// <summary>
        /// Resolves exclusions.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>
        /// <returns>The resulting exclusions.</returns>

        private static ObstacleField ResolveExclusions
            (
            HaulBuilderResult Result,
            AgdField Field,
            Grid Grid,
            HaulBuilderOptions Options
            )
        {
            // Exclusion polygon parsing mirrors CLI behavior and enables both planning and routing detours.
            if (Options.ExcludePolygonSpecs.Count <= 0)
            {
                return HaulBuilder.Obstacles.EMPTY_OBSTACLES;
            }

            List<List<(Double Lat, Double Lon)>> Rings = ParsePolygonSpecs(Options.ExcludePolygonSpecs);
            List<List<(Double X, Double Y)>> RingsXy = new List<List<(Double X, Double Y)>>();
            foreach (List<(Double Lat, Double Lon)> Ring in Rings)
            {
                RingsXy.Add(Agd.ProjectLatlonRing(Ring));
            }

            GridMath.ApplyExclusions(Grid, RingsXy);
            Double ClearanceM = ((Options.EquipmentWidthFt * Constants.FEET_TO_METERS) / 2.0);
            ObstacleField ObstacleFieldResult = ObstacleField.FromRings(Grid.Exclusions, ClearanceM);
            Result.Messages.Add(String.Format(CultureInfo.InvariantCulture, "Applied {0} exclusion polygon(s).", Rings.Count));
            return ObstacleFieldResult;
        }

        /// <summary>
        /// Builds zone sequence.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void BuildZoneSequence
            (
            HaulBuilderResult Result,
            Grid Grid,
            AgdField Field,
            Route Route,
            HaulBuilderOptions Options
            )
        {
            // Zone sequencing condenses hundreds of passes into a coarse operational work order.
            List<ZoneStep> Steps = Sequence.SequenceCutZones(
                Grid, Field, Route, HaulSettingConstants.ZoneCount, HaulSettingConstants.RandomSeed);
            Result.ZoneSteps.AddRange(Steps);
            if (Steps.Count > 0)
            {
                String Csv = BuildZoneCsv(Steps);
                Result.CsvTextByName["zone_sequence"] = Csv;
                Byte[] Overlay = Render.OverlayZoneWaypoints(
                    Result.PngBytesByName["main"], Grid, Steps,
                    HaulSettingConstants.PixelsPerCell);
                Result.PngBytesByName["main_with_zones"] = Overlay;
            }
        }

        /// <summary>
        /// Builds pairs.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void BuildPairs
            (
            HaulBuilderResult Result,
            Grid Grid,
            AgdField Field,
            Route Route,
            HaulBuilderOptions Options
            )
        {
            // Pair rows are built explicitly so the engine never relies on file-backed CSV helpers.
            TimeParams TimeParams = new TimeParams(
                Options.CutSpeedMph,
                Options.LoadedTravelSpeedMph,
                Options.FillSpeedMph,
                Options.UnloadedTravelSpeedMph,
                Options.AccelerationTimeS,
                Options.DecelerationTimeS,
                Options.FieldEfficiency,
                Options.TurnSpeedMph);
            Double TotalCutBcyBefore = 0.0;
            Double TotalFillBcyBefore = 0.0;
            for (Int32 Iter = 0; Iter < Route.OrderedPasses.Count; Iter += 1)
            {
                Pass Pass = Route.OrderedPasses[Iter];
                Double RouteTimeS = TimeModel.EstimatePassTime(Grid, Pass, TimeParams);
                Result.CutFillPairs.Add(
                    new CutFillPair(
                        Iter + 1,
                        Pass.LoadBcy,
                        Pass.HaulDistanceM,
                        Pass.CutStartXy,
                        Pass.CutEndXy,
                        Pass.FillStartXy,
                        Pass.FillEndXy,
                        TotalCutBcyBefore,
                        TotalFillBcyBefore,
                        RouteTimeS));
                TotalCutBcyBefore += TimeModel.PassCutBcy(Grid, Pass);
                TotalFillBcyBefore += TimeModel.PassFillBcy(Grid, Pass);
            }

            if (Options.IncludeCutFillPairCsv)
            {
                Result.CsvTextByName["cut_fill_pairs"] = BuildPairsCsv(Result.CutFillPairs, Field);
            }

            if (Options.IncludeCutFillPairPng)
            {
                Result.PngBytesByName["cut_fill_pairs"] = Render.RenderPassPairsPng(
                    Grid,
                    Route.OrderedPasses,
                    HaulSettingConstants.PixelsPerCell);
            }
        }

        /// <summary>
        /// Builds guidance.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="Obstacles">The obstacles used by the operation.</param>
        /// <param name="HeadingDeg">Direction in degrees.</param>
        /// <param name="Options">Configuration controlling the operation.</param>
        /// <param name="PrecomputedPlan">The precomputed plan used by the operation.</param>
        /// <param name="GuidanceProgress">Optional guidance-build progress reporter.</param>
        /// <param name="CancellationToken">Cancellation token observed during guidance construction.</param>

        private static void BuildGuidance
            (
            HaulBuilderResult Result,
            Grid Grid,
            AgdField Field,
            Route Route,
            ObstacleField Obstacles,
            Double HeadingDeg,
            HaulBuilderOptions Options,
            GuidancePlanner.BuildResult? PrecomputedPlan = null,
            IProgress<GuidanceBuildProgress>? GuidanceProgress = null,
            CancellationToken CancellationToken = default,
            RoadPadSurface? Roads = null
            )
        {
            // Exact production guidance is mandatory for every completed haul plan.
            MonotonicGuidanceProgress? MonotonicProgress =
                GuidanceProgress == null
                    ? null
                    : new MonotonicGuidanceProgress(GuidanceProgress);
            Action<String, Int32, Int32>? PlannerProgress = MonotonicProgress == null
                ? null
                : MonotonicProgress.Report;

            if (Route.OrderedPasses != null)
            {
                Result.Messages.Add(CutPieceMarkMessage("before guidance", Route.OrderedPasses));
            }

            GuidancePlanner.BuildResult Plan = PrecomputedPlan
                ?? GuidancePlanner.Build(
                    Route,
                    Grid,
                    Field,
                    HeadingDeg,
                    Options,
                    Progress: PlannerProgress,
                    Diagnostic: Message => Result.Messages.Add(Message),
                    CancellationToken: CancellationToken);

            if (Obstacles.Active)
            {
                (Plan, GuidanceObstacleRouter.Result StaticRouting) =
                    GuidancePlanner.ApplyObstacleRouting(
                        Plan,
                        Route,
                        Grid,
                        Field,
                        HeadingDeg,
                        Options,
                        Obstacles);
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Guidance routed {0} blade-up move(s) around exclusion polygons; {1} high-risk move(s) require manual control; added distance {2:F1} m.",
                    StaticRouting.StaticDetourCount,
                    StaticRouting.ManualMoveCount,
                    StaticRouting.AddedDistanceM));
            }

            Dictionary<Int32, ObstacleField>? GuidanceArmObstacles =
                ToGuidanceObstacleFields(Result.ArmObstacles);
            if ((GuidanceArmObstacles != null)
                && (GuidanceArmObstacles.Count > 0))
            {
                Double BeforePivotS = Plan.Timing.TotalSeconds;
                Result.PivotExtraHaulM = CalculatePivotExtraHaulM(
                    Route, Obstacles, GuidanceArmObstacles);
                (Plan, GuidanceObstacleRouter.Result PivotRouting) =
                    GuidancePlanner.ApplyObstacleRouting(
                        Plan,
                        Route,
                        Grid,
                        Field,
                        HeadingDeg,
                        Options,
                        Obstacles,
                        GuidanceArmObstacles);
                Result.PivotAddedTimeS = Math.Max(
                    0.0, Plan.Timing.TotalSeconds - BeforePivotS);
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Guidance routed {0} blade-up move(s) around the parked pivot arm; {1} high-risk move(s) require manual control; added {2:F1} m and {3:F1} s.",
                    PivotRouting.PivotDetourCount,
                    PivotRouting.ManualMoveCount,
                    PivotRouting.AddedDistanceM,
                    Result.PivotAddedTimeS));
            }
            Plan = AppendDeferredCleanupRoutes(
                Result,
                Plan,
                Grid,
                Field,
                Route,
                HeadingDeg,
                Options,
                PlannerProgress,
                CancellationToken);
            Plan = PublishLoadedHauls(Result, Plan, Grid, Field, HeadingDeg, Options);
            Plan = StopFinishing(Result, Plan, Grid, Field, HeadingDeg, Options, Roads, CancellationToken);
            GuidanceResult Guidance = Plan.Guidance;
            Result.Guidance = Guidance;
            Result.GuidancePoints.Clear();
            Result.GuidancePoints.AddRange(Guidance.Points);
            Result.LifecycleGuidance = Plan.Lifecycle;
            Result.FailedRouteCount = Plan.FailedRouteCount;
            Result.RepackedRouteCount = Plan.RepackedRouteCount;
            Result.Unroutable = new List<UnroutableWork>(Plan.Unroutable);
            PublishFinishing(Result, Grid, Plan.FinishingCells);
            PublishDrivability(Result, Options);
            if (Plan.FailedRouteCount > 0)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Guidance could not build {0} route(s). Their soil was packed again into {1} route(s).",
                    Plan.FailedRouteCount,
                    Plan.RepackedRouteCount));
            }

            foreach (UnroutableWork Item in Plan.Unroutable)
            {
                Result.Messages.Add(Item.Line);
            }

            Result.DetailedGuidanceTime = Plan.Timing;

            // Callers that read GuidancePoints do not need the multi-hundred-megabyte CSV.
            if (Options.IncludeGuidanceCsv)
            {
                Result.CsvTextByName["guidance"] = BuildGuidanceCsv(Guidance.Points);
            }
            if (Options.IncludeGuidancePng)
            {
                Result.PngBytesByName["guidance"] = Render.RenderGuidancePng(
                    Grid,
                    Guidance.Points,
                    HaulSettingConstants.PixelsPerCell,
                    Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
                    Result.Route?.OrderedPasses);
            }

            BuildPairSamples(Result, Grid, Guidance.Points, Options);
            BuildRouteGuidanceImages(Result, Grid, Options);
            BuildRouteTriplets(Result, Grid, Options);
        }

        /// <summary>
        /// Leaves out hauls that cost too much for the soil they move, then hauls any spot too deep to leave.
        /// </summary>
        /// <param name="Result">Run whose route and pass list change.</param>
        /// <param name="Plan">Final guidance plan, aligned with the published route.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Field">AGD field model.</param>
        /// <param name="HeadingDeg">Lane axis heading.</param>
        /// <param name="Options">Production options.</param>
        /// <param name="Roads">Road surface. Null when the field has none.</param>
        /// <param name="CancellationToken">Cancellation token.</param>
        /// <returns>The plan for the hauls that stay. The same plan when every rule is off.</returns>
        private static GuidancePlanner.BuildResult StopFinishing
            (
            HaulBuilderResult Result,
            GuidancePlanner.BuildResult Plan,
            Grid Grid,
            AgdField Field,
            Double HeadingDeg,
            HaulBuilderOptions Options,
            RoadPadSurface? Roads,
            CancellationToken CancellationToken
            )
        {
            if (!FinishStop.IsOn(Options.Optimization) || (Result.Route == null))
            {
                return Plan;
            }

            if ((Roads != null) && (Roads.StagePasses == null))
            {
                // The road stage has not taken its soil yet, so what is left on the field is not known.
                Result.Messages.Add("Finishing stop was skipped. The road stage had not run.");
                return Plan;
            }

            Route Before = Result.Route;
            Double[,] LeftM = FinishStop.ResidualM(Grid, Before.OrderedPasses, Roads, AddRoadStage: true);
            FinishStop.Choice Choice = FinishStop.Choose(
                Before.OrderedPasses,
                Plan.Timing.RouteSeconds,
                LeftM,
                Grid,
                Roads,
                Options);
            Route After = Before;
            if (Choice.Hauls.Count > 0)
            {
                (Plan, After) = GuidancePlanner.RemoveHauls(
                    Plan, Before, Choice.Hauls, Grid, Field, HeadingDeg, Options);
            }

            Result.FinishStopHaulCount = Choice.Hauls.Count;
            Result.FinishStopBcy = Choice.LoadBcy;
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Finishing stop left {0} haul(s), {1:F1} BCY and {2:F2} h. Median load cost {3:F1} s/BCY. Cut left outside the band {4:F1} BCY/acre.",
                Choice.Hauls.Count,
                Choice.LoadBcy,
                Choice.Seconds / Constants.SECONDS_PER_HOUR,
                Choice.MedianSecondsPerBcy,
                Choice.LeftPerAcre));

            List<Pass> Deep = FinishStop.DeepTrips((Double[,])LeftM.Clone(), Grid, Options);
            if (Deep.Count > 0)
            {
                Int32 Planned = Deep.Count;
                Route DeepRoute = new Route(Enumerable.Range(0, Deep.Count).ToList(), Deep, 0.0);
                GuidancePlanner.BuildResult DeepPlan = GuidancePlanner.Build(
                    DeepRoute,
                    Grid,
                    Field,
                    HeadingDeg,
                    CloneOptions(Options),
                    Progress: null,
                    Diagnostic: Message => Result.Messages.Add(Message),
                    CancellationToken: CancellationToken);
                (DeepPlan, DeepRoute) = GuidancePlanner.RemoveHalfDrivenHauls(
                    DeepPlan, DeepRoute, Grid, Field, HeadingDeg, Options);
                if (DeepRoute.OrderedPasses.Count > 0)
                {
                    Int32 HeadCount = After.OrderedPasses.Count;
                    List<Pass> Combined = After.OrderedPasses.Concat(DeepRoute.OrderedPasses).ToList();
                    After = new Route(
                        Enumerable.Range(0, Combined.Count).ToList(),
                        Combined,
                        After.TotalDeadheadM);
                    Plan = GuidancePlanner.Concatenate(
                        Plan, DeepPlan, After, Grid, Field, HeadingDeg, Options, HeadCount, new List<Int32>());
                }

                Result.DeepSpotHaulCount = DeepRoute.OrderedPasses.Count;
                Result.DeepSpotBcy = DeepRoute.OrderedPasses.Sum(Pass => Pass.LoadBcy);
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Added {0} haul(s), {1:F1} BCY, for spots more than {2:F0} mm off the target. {3} were planned before guidance.",
                    Result.DeepSpotHaulCount,
                    Result.DeepSpotBcy,
                    Options.Optimization.DeepSpotMm,
                    Planned));
            }

            LeftM = FinishStop.ResidualM(Grid, After.OrderedPasses, Roads, AddRoadStage: true);
            // The list was built haul by haul. After these changes the surface is the honest source.
            Plan.FinishingCells.Clear();
            Plan.FinishingCells.AddRange(FinishStop.FinishingCells(LeftM, Grid, FinishStop.BandMetres(Options)));
            if (!ReferenceEquals(Before, After))
            {
                Result.Route = After;
                if (Result.PassResult != null)
                {
                    Result.PassResult = new PassResult(
                        new List<Pass>(After.OrderedPasses),
                        Result.PassResult.Rounds,
                        Result.PassResult.UnmatchedCutBcy,
                        Result.PassResult.UnmatchedFillBcy);
                }
            }

            return Plan;
        }

        /// <summary>
        /// Ends the job with one drag coverage of the open field, and reports the spots it leaves deep.
        /// It runs after the haul clock is built, so its hours are reported on their own.
        /// </summary>
        /// <param name="Result">Finished run. The coverage is added as its last finishing pass.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Roads">Road surface. The blade stays up on it. Null when the field has none.</param>
        /// <param name="Options">Production options.</param>
        private static void AddDragPass
            (
            HaulBuilderResult Result,
            Grid Grid,
            RoadPadSurface? Roads,
            HaulBuilderOptions Options
            )
        {
            if (Result.Route == null)
            {
                return;
            }

            // Road trips are on the published route now, so the stage is not added again.
            Double[,] LeftM = FinishStop.ResidualM(Grid, Result.Route.OrderedPasses, Roads, AddRoadStage: false);
            if (Options.Optimization.FinishDragPass)
            {
                Boolean[,] Blocked = new Boolean[Grid.Height, Grid.Width];
                for (Int32 By = 0; By < Grid.Height; By += 1)
                {
                    for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                    {
                        Blocked[By, Bx] = FinishStop.IsRoadCell(Roads, By, Bx);
                    }
                }

                DragPass? Drag = DragPass.Plan(LeftM, Blocked, Grid, FinishStop.BandMetres(Options), Options);
                Result.DragPass = Drag;
                if (Drag != null)
                {
                    if (Drag.Work != null)
                    {
                        Result.Route.OrderedPasses.Add(Drag.Work);
                        Result.Route.Order = Enumerable.Range(0, Result.Route.OrderedPasses.Count).ToList();
                        if ((Result.PassResult != null)
                            && !ReferenceEquals(Result.PassResult.Passes, Result.Route.OrderedPasses))
                        {
                            Result.PassResult.Passes.Add(Drag.Work);
                        }

                        FinishStop.Apply(LeftM, new[] { Drag.Work });
                    }

                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Drag coverage: {0} lines at {1:F0} deg, {2:F0} m, {3:F2} h, {4:F1} BCY moved. Cut left outside the band {5:F1} BCY/acre.",
                        Drag.Lines.Count,
                        Drag.HeadingDeg,
                        Drag.DistanceM,
                        Drag.Hours,
                        Drag.MovedBcy,
                        FinishStop.CutLeftPerAcre(LeftM, Grid, Roads, FinishStop.BandMetres(Options))));
                }
            }

            if (Options.Optimization.DeepSpotMm > 0.0)
            {
                (Int32 Cells, Double WorstM, Int32 Bx, Int32 By) Deep = FinishStop.DeepLeft(
                    LeftM, Options.Optimization.DeepSpotMm / Constants.MILLIMETERS_PER_METER);
                Result.DeepSpotCellCount = Deep.Cells;
                if (Deep.Cells > 0)
                {
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "WARNING: {0} cell(s) are still more than {1:F0} mm off the target. Worst {2:F0} mm {3} at ({4},{5}). No haul reached them.",
                        Deep.Cells,
                        Options.Optimization.DeepSpotMm,
                        Math.Abs(Deep.WorstM) * Constants.MILLIMETERS_PER_METER,
                        Deep.WorstM > 0.0 ? "high" : "low",
                        Deep.Bx,
                        Deep.By));
                }
            }
        }

        /// <summary>
        /// Drops hauls whose cut or fill could not be driven, so no route fills without cutting first.
        /// </summary>
        /// <param name="Result">Run whose route and pass list lose those hauls.</param>
        /// <param name="Plan">Final guidance plan, aligned with the published route.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Field">AGD field model.</param>
        /// <param name="HeadingDeg">Lane axis heading.</param>
        /// <param name="Options">Production options.</param>
        /// <returns>The plan for the hauls that stay.</returns>
        private static GuidancePlanner.BuildResult PublishLoadedHauls
            (
            HaulBuilderResult Result,
            GuidancePlanner.BuildResult Plan,
            Grid Grid,
            AgdField Field,
            Double HeadingDeg,
            HaulBuilderOptions Options
            )
        {
            if (Result.Route == null)
            {
                return Plan;
            }

            Route Before = Result.Route;
            (GuidancePlanner.BuildResult Kept, Route After) = GuidancePlanner.RemoveHalfDrivenHauls(
                Plan,
                Before,
                Grid,
                Field,
                HeadingDeg,
                Options);
            if (ReferenceEquals(Before, After))
            {
                return Plan;
            }

            Result.Route = After;
            if (Result.PassResult != null)
            {
                Result.PassResult = new PassResult(
                    new List<Pass>(After.OrderedPasses),
                    Result.PassResult.Rounds,
                    Result.PassResult.UnmatchedCutBcy,
                    Result.PassResult.UnmatchedFillBcy);
            }

            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Left {0} haul(s) ({1:F1} BCY) for finishing because the scraper could not drive both the cut and the fill.",
                Before.OrderedPasses.Count - After.OrderedPasses.Count,
                Before.OrderedPasses.Sum(Pass => Pass.LoadBcy) - After.OrderedPasses.Sum(Pass => Pass.LoadBcy)));
            return Kept;
        }

        /// <summary>
        /// The sweep passes that were built at the end of the cleanup list.
        /// </summary>
        /// <param name="Cleanup">Cleanup cycles.</param>
        /// <returns>Those passes. Empty when there is no sweep.</returns>
        private static HashSet<Pass> SweepTail
            (
            HaulDeferredCleanupCompleter.Result Cleanup
            )
        {
            HashSet<Pass> Tail = new HashSet<Pass>();
            Int32 Count = Math.Max(0, Math.Min(Cleanup.OrderedTailCount, Cleanup.Passes.Count));
            for (Int32 Index = Cleanup.Passes.Count - Count; Index < Cleanup.Passes.Count; Index += 1)
            {
                Tail.Add(Cleanup.Passes[Index]);
            }

            return Tail;
        }

        /// <summary>
        /// Puts the sweep passes back at the end, in the order they still appear.
        /// Packed trips in front of them may be reordered. The sweeps may not.
        /// </summary>
        /// <param name="Cleanup">Cleanup cycles about to be routed.</param>
        /// <param name="SweepPasses">Passes built as the serpentine tail.</param>
        private static void PinSweepTail
            (
            HaulDeferredCleanupCompleter.Result Cleanup,
            HashSet<Pass> SweepPasses
            )
        {
            if ((SweepPasses == null) || (SweepPasses.Count == 0))
            {
                Cleanup.OrderedTailCount = 0;
                return;
            }

            List<Pass> Head = new List<Pass>();
            List<Pass> Tail = new List<Pass>();
            foreach (Pass Pass in Cleanup.Passes)
            {
                if (SweepPasses.Contains(Pass))
                {
                    Tail.Add(Pass);
                }
                else
                {
                    Head.Add(Pass);
                }
            }

            Cleanup.Passes.Clear();
            Cleanup.Passes.AddRange(Head);
            Cleanup.Passes.AddRange(Tail);
            Cleanup.OrderedTailCount = Tail.Count;
        }

        /// <summary>
        /// Orders cleanup passes. Packed trips may be reordered for travel.
        /// The sweep tail stays in the serpentine order it was built in.
        /// </summary>
        /// <param name="Cleanup">Cleanup cycles, sweeps at the end.</param>
        /// <param name="Options">Production options for the travel order.</param>
        /// <returns>The cleanup route.</returns>
        private static Route RouteCleanupPasses
            (
            HaulDeferredCleanupCompleter.Result Cleanup,
            HaulBuilderOptions Options
            )
        {
            Int32 Tail = Math.Max(0, Math.Min(Cleanup.OrderedTailCount, Cleanup.Passes.Count));
            Int32 HeadCount = Cleanup.Passes.Count - Tail;
            List<Pass> Ordered = new List<Pass>();
            Double DeadheadM = 0.0;
            if (HeadCount > 0)
            {
                List<Pass> Head = Cleanup.Passes.GetRange(0, HeadCount);
                Route HeadRoute = Routing.SequencePasses(
                    Head,
                    1500,
                    GradeReturn: true,
                    DirectionAware: true,
                    Options.UnloadedTravelSpeedMph,
                    Options.TurnSpeedMph,
                    Options.MinimumTurningDiameterFt,
                    HaulBuilder.Obstacles.EMPTY_OBSTACLES,
                    StartCandidateCount: 8,
                    OrderByDistance: Options.Optimization.OptimizeRouteOrderByDistance);
                Ordered.AddRange(HeadRoute.OrderedPasses);
                DeadheadM += HeadRoute.TotalDeadheadM;
            }

            if (Tail > 0)
            {
                List<Pass> TailPasses = Cleanup.Passes.GetRange(HeadCount, Tail);
                if (Ordered.Count > 0)
                {
                    DeadheadM += Hop(Ordered[Ordered.Count - 1], TailPasses[0]);
                }

                for (Int32 Index = 1; Index < TailPasses.Count; Index += 1)
                {
                    DeadheadM += Hop(TailPasses[Index - 1], TailPasses[Index]);
                }

                Ordered.AddRange(TailPasses);
            }

            return new Route(
                Enumerable.Range(0, Ordered.Count).ToList(),
                Ordered,
                DeadheadM);
        }

        /// <summary>Straight distance from one trip's fill to the next trip's cut.</summary>
        /// <param name="From">Trip that was just spread.</param>
        /// <param name="To">Trip that cuts next.</param>
        /// <returns>Metres.</returns>
        private static Double Hop
            (
            Pass From,
            Pass To
            )
        {
            Double Dx = To.CutStartXy.X - From.FillEndXy.X;
            Double Dy = To.CutStartXy.Y - From.FillEndXy.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>
        /// Removes deferred rows that were handed to finishing, so they are not counted twice.
        /// </summary>
        /// <param name="Deferred">Deferred list. Rows are removed in place.</param>
        /// <param name="Finishing">Cells the finishing pass took.</param>
        private static void DropFinishing
            (
            List<HaulDeferredWork> Deferred,
            IReadOnlyList<FinishingCell> Finishing
            )
        {
            if ((Deferred == null) || (Finishing == null) || (Finishing.Count == 0))
            {
                return;
            }

            HashSet<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By)> Taken =
                new HashSet<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By)>();
            foreach (FinishingCell Cell in Finishing)
            {
                Taken.Add((Cell.Kind, Cell.Bx, Cell.By));
            }

            Deferred.RemoveAll(Entry => Taken.Contains((Entry.Kind, Entry.Cell.Bx, Entry.Cell.By)));
        }

        /// <summary>
        /// Records every cell handed to finishing, and the deepest of them.
        /// </summary>
        /// <param name="Result">Run that receives the list and the messages.</param>
        /// <param name="Grid">Field grid for the bank-volume conversion.</param>
        /// <param name="Extra">Cells handed over without a scraper route.</param>
        private static void PublishFinishing
            (
            HaulBuilderResult Result,
            Grid Grid,
            IReadOnlyList<FinishingCell> Extra
            )
        {
            List<FinishingCell> Cells = new List<FinishingCell>();
            HashSet<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By)> Seen =
                new HashSet<(HaulLaneBuilder.WorkKind Kind, Int32 Bx, Int32 By)>();
            void Add(FinishingCell Cell)
            {
                if (!(Cell.DepthM > 0.0))
                {
                    return;
                }

                if (!Seen.Add((Cell.Kind, Cell.Bx, Cell.By)))
                {
                    return;
                }

                Cells.Add(Cell);
            }

            if (Extra != null)
            {
                foreach (FinishingCell Cell in Extra)
                {
                    Add(Cell);
                }
            }

            if ((Result.Route != null) && (Grid != null))
            {
                Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
                Double FillPer = CutPer * Grid.Compaction;
                foreach (Pass Pass in Result.Route.OrderedPasses)
                {
                    if (!Pass.Finishing)
                    {
                        continue;
                    }

                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
                    {
                        Add(new FinishingCell(
                            Entry.Cell.Bx,
                            Entry.Cell.By,
                            HaulLaneBuilder.WorkKind.Cut,
                            Entry.DepthM,
                            Entry.DepthM * CutPer));
                    }

                    foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
                    {
                        Add(new FinishingCell(
                            Entry.Cell.Bx,
                            Entry.Cell.By,
                            HaulLaneBuilder.WorkKind.Fill,
                            Entry.DepthM,
                            Entry.DepthM * FillPer));
                    }
                }
            }

            Cells.Sort((Left, Right) =>
            {
                Int32 By = Left.By.CompareTo(Right.By);
                if (By != 0)
                {
                    return By;
                }

                Int32 Bx = Left.Bx.CompareTo(Right.Bx);
                if (Bx != 0)
                {
                    return Bx;
                }

                return Left.Kind.CompareTo(Right.Kind);
            });
            Result.FinishingCells = Cells;
            Double Total = 0.0;
            Double MaxDepth = 0.0;
            foreach (FinishingCell Cell in Cells)
            {
                Total += Cell.VolumeBcy;
                if (Cell.DepthM > MaxDepth)
                {
                    MaxDepth = Cell.DepthM;
                }
            }

            Result.FinishingHandedBcy = Total;
            Result.FinishingMaxDepthM = MaxDepth;
            if (!(Total > 0.0))
            {
                return;
            }

            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Handed {0:F3} BCY to the finishing pass. Deepest cell {1:F1} mm.",
                Total,
                MaxDepth * Constants.MILLIMETERS_PER_METER));
            foreach (FinishingCell Cell in Cells)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Finishing {0} cell ({1},{2}) {3:F3} BCY, depth {4:F1} mm.",
                    Cell.Kind == HaulLaneBuilder.WorkKind.Cut ? "cut" : "fill",
                    Cell.Bx,
                    Cell.By,
                    Cell.VolumeBcy,
                    Cell.DepthM * Constants.MILLIMETERS_PER_METER));
            }
        }

        /// <summary>
        /// Samples every guided route. Tests throw. Designer keeps the plan and lists the routes.
        /// </summary>
        /// <param name="Result">Run that receives the warning list.</param>
        /// <param name="Options">Production options. The turning diameter is the radius limit.</param>
        private static void PublishDrivability
            (
            HaulBuilderResult Result,
            HaulBuilderOptions Options
            )
        {
            Double DiameterFt = (Options != null) && (Options.MinimumTurningDiameterFt > 0.0)
                ? Options.MinimumTurningDiameterFt
                : Constants.DEFAULT_TURNING_CIRCLE_FT;
            Double RadiusM = DiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            DrivabilityCheck.CurveInspection Curves =
                DrivabilityCheck.Inspect(Result.LifecycleGuidance, RadiusM);
            List<DrivabilityIssue> Issues = Curves.Issues;
            Result.DrivabilityIssues = Issues;
            Result.WindowMinimumRadiusM = Curves.MinimumRadiusM;
            // Every connector the published guidance drives, including a Current lineup
            // the join repair left in place. A rebuilt connector is not a special case.
            LeaveFieldMeasure.NoteLifecycle(Result.Grid, Result.LifecycleGuidance?.Segments);
            Result.LeaveField = LeaveFieldMeasure.CurrentReport;
            List<LifecyclePlanner.Segment>? Forbidden = Result.LifecycleGuidance?.LeavingForbiddenSegments;
            if (Forbidden != null)
            {
                // The shadow lifecycle is the same hauls with leaving curves refused. It is not published.
                LifecyclePlanner.Result Shadow = new LifecyclePlanner.Result(
                    true,
                    Forbidden,
                    0,
                    0.0,
                    String.Empty);
                Int32 ForbiddenWarnings = DrivabilityCheck.Check(Shadow, RadiusM).Count;
                LeaveFieldMeasure.SetForbiddenWarnings(ForbiddenWarnings);
            }

            if (Result.LeaveField != null)
            {
                Result.Messages.Add(Result.LeaveField.Format());
            }
            foreach (DrivabilityIssue Issue in Issues)
            {
                Result.Messages.Add(Issue.Warning);
            }

            if (DrivabilityCheck.ThrowOnViolation && (Issues.Count > 0))
            {
                throw new InvalidOperationException(
                    String.Join("; ", Issues.ConvertAll(Issue => Issue.Warning)));
            }
        }


        /// <summary>
        /// Checks every published haul is one balanced cycle.
        /// Tests throw. A reference run keeps the plan and lists the hauls.
        /// </summary>
        /// <summary>
        /// Route number each haul had when guidance was built.
        /// A missing route is an empty map.
        /// </summary>
        /// <param name="Route">Published route after guidance and before road trips are inserted.</param>
        /// <returns>The map. The first copy of a haul wins.</returns>
        private static Dictionary<Pass, Int32> GuidedNumbers
            (
            Route Route
            )
        {
            Dictionary<Pass, Int32> Map = new Dictionary<Pass, Int32>();
            if ((Route == null) || (Route.OrderedPasses == null))
            {
                return Map;
            }

            for (Int32 Index = 0; Index < Route.OrderedPasses.Count; Index += 1)
            {
                Pass Pass = Route.OrderedPasses[Index];
                if ((Pass != null) && !Map.ContainsKey(Pass))
                {
                    Map[Pass] = Index + 1;
                }
            }

            return Map;
        }

        /// <summary>
        /// Records one floor or sweep apply on the result and in the message list.
        /// </summary>
        /// <param name="Result">Run that receives the counts.</param>
        /// <param name="Outcome">What that apply removed and added.</param>
        /// <param name="When">Where in the run this apply happened.</param>
        private static void NotePublishFloor
            (
            HaulBuilderResult Result,
            PublishFloor.Outcome Outcome,
            String When
            )
        {
            if ((Outcome == null) || (Result == null) || (Result.Options == null))
            {
                return;
            }

            Result.UnpublishedHaulCount += Outcome.Dropped;
            Result.UnpublishedLoadBcy += Outcome.DroppedBcy;
            Result.ResidueSweepHaulCount += Outcome.Swept;
            Result.ResidueSweepBcy += Outcome.SweptBcy;
            if (Outcome.Dropped > 0)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Minimum load {0:P0} left {1} hauls unpublished {2} ({3:F3} BCY). Their cells stay on the grid.",
                    Result.Options.MinTripLoadPct,
                    Outcome.Dropped,
                    When,
                    Outcome.DroppedBcy));
            }

            if (Outcome.Swept > 0)
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Residue sweep published {0} hauls {1} ({2:F3} BCY). A haul under the floor was left as residue.",
                    Outcome.Swept,
                    When,
                    Outcome.SweptBcy));
            }
        }

        /// <summary>
        /// Checks every published haul is one balanced cycle, after the bowls are closed.
        /// Tests throw. A reference run keeps the plan and lists the hauls.
        /// </summary>
        /// <param name="Result">Run that receives the violation list.</param>
        /// <param name="GuidedRouteNumber">Guidance route number of each haul still on the route.</param>
        private static void PublishCycleCheck
            (
            HaulBuilderResult Result,
            Dictionary<Pass, Int32> GuidedRouteNumber
            )
        {
            Double Area = 0.0;
            Double Ratio = Constants.DEFAULT_COMPACTION;
            if (Result.Grid != null)
            {
                Area = Result.Grid.AreaM2 * Constants.M3_TO_CY;
                if (Result.Grid.Compaction > 0.0)
                {
                    Ratio = Result.Grid.Compaction;
                }
            }

            List<CycleViolation> Violations = CycleCheck.Check(
                Result.Route?.OrderedPasses,
                Result.LifecycleGuidance,
                Area,
                Ratio,
                GuidedRouteNumber);
            Result.CycleViolations = Violations;
            foreach (CycleViolation Violation in Violations)
            {
                Result.Messages.Add(Violation.Warning);
            }

            if (CycleCheck.ThrowOnViolation && (Violations.Count > 0))
            {
                throw new InvalidOperationException(
                    String.Join("; ", Violations.ConvertAll(Violation => Violation.Warning)));
            }
        }

        /// <summary>
        /// Sequences a route whose specks have already been merged or handed to finishing.
        /// The previous guidance described the routes before that merge.
        /// </summary>
        /// <param name="Result">Pipeline result. Receives the settled route.</param>
        /// <param name="Passes">Routes after the speck settle, in drive order.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Field">AGD field model.</param>
        /// <param name="HeadingDeg">Lane axis heading.</param>
        /// <param name="Options">Production options.</param>
        /// <param name="DeadheadM">Deadhead already counted on the main route.</param>
        /// <param name="PlannerProgress">Optional guidance progress sink.</param>
        /// <param name="CancellationToken">Cancellation token.</param>
        /// <returns>Guidance for the settled route.</returns>
        private static GuidancePlanner.BuildResult GuideSettledRoute
            (
            HaulBuilderResult Result,
            List<Pass> Passes,
            Grid Grid,
            AgdField Field,
            Double HeadingDeg,
            HaulBuilderOptions Options,
            Double DeadheadM,
            Action<String, Int32, Int32>? PlannerProgress,
            CancellationToken CancellationToken
            )
        {
            Route Settled = new Route(
                Enumerable.Range(0, Passes.Count).ToList(),
                Passes,
                DeadheadM);
            GuidancePlanner.BuildResult Built = GuidancePlanner.Build(
                Settled,
                Grid,
                Field,
                HeadingDeg,
                Options,
                Progress: PlannerProgress,
                Diagnostic: Message => Result.Messages.Add(Message),
                CancellationToken: CancellationToken);
            Result.Route = Settled;
            if (Result.PassResult != null)
            {
                Result.PassResult = new PassResult(
                    Settled.OrderedPasses,
                    Result.PassResult.Rounds,
                    Result.PassResult.UnmatchedCutBcy,
                    Result.PassResult.UnmatchedFillBcy);
            }

            Int32 CleanupCount = 0;
            Double CleanupBcy = 0.0;
            foreach (Pass Pass in Settled.OrderedPasses)
            {
                if (Pass.Finishing
                    || (Pass.SoilSource == RouteSoilSource.Cleanup)
                    || (Pass.SoilSource == RouteSoilSource.Packing))
                {
                    CleanupCount += 1;
                    CleanupBcy += Pass.LoadBcy;
                }
            }

            Result.CleanupRouteCount = CleanupCount;
            Result.CleanupRouteBcy = CleanupBcy;
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Speck routes joined earlier passes. Guidance was rebuilt for {0} route(s).",
                Settled.OrderedPasses.Count));
            return Built;
        }

        /// <summary>
        /// Rebuilds guidance-deferred scraps into area-grouped haul routes appended
        /// at end of job, then records any leftovers that still cannot be paired.
        /// </summary>
        /// <param name="Result">Pipeline result to update.</param>
        /// <param name="Plan">Main-job guidance plan.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Field">AGD field model.</param>
        /// <param name="Route">Current routed pass order (mutated when cleanup is appended).</param>
        /// <param name="HeadingDeg">Lane axis heading.</param>
        /// <param name="Options">Production options.</param>
        /// <param name="PlannerProgress">Optional guidance progress sink.</param>
        /// <param name="CancellationToken">Cancellation token.</param>
        /// <returns>Guidance plan including any cleanup tail.</returns>
        private static GuidancePlanner.BuildResult AppendDeferredCleanupRoutes
            (
            HaulBuilderResult Result,
            GuidancePlanner.BuildResult Plan,
            Grid Grid,
            AgdField Field,
            Route Route,
            Double HeadingDeg,
            HaulBuilderOptions Options,
            Action<String, Int32, Int32>? PlannerProgress,
            CancellationToken CancellationToken
            )
        {
            FlowField Flow = Result.Flow
                ?? throw new InvalidOperationException(
                    "Deferred cleanup requires a computed flow field.");
            Double ScraperBcy = Options.ScraperCapacityLcy / Options.SwellFactor;
            // Intent: pack nearby deferred scraps into local area cycles at job end.
            HaulDeferredCleanupCompleter.Result Cleanup =
                HaulDeferredCleanupCompleter.Complete(
                    Plan.Passes,
                    Grid,
                    Flow,
                    ScraperBcy,
                    HaulBuilder.Obstacles.EMPTY_OBSTACLES,
                    Options.ToleranceMm,
                    Options.MinimumTurningDiameterFt,
                    CleanupSweeps.ApproachHeadingDeg(Route.OrderedPasses, Grid));
            // Intent: typed values, so a caller does not parse message text. With
            // no cleanup build, the main build is also the last build.
            Result.GuidanceSequenceFailureCount =
                Plan.Passes.Count(PassPlan => PassPlan.DeferredEntirePass);
            Result.UnsequenceablePassCount = Result.GuidanceSequenceFailureCount;
            // Intent: depth that the main build neither drove nor deferred is
            // still owed, whichever branch follows.
            List<HaulDeferredWork> StillDeferred =
                new List<HaulDeferredWork>(Cleanup.RemainingDeferred);
            StillDeferred.AddRange(BuildUnrecordedDeferred(Grid, Plan.Passes));
            // Intent: cleanup labels every leftover as a sequence failure.
            // Cells the main build omitted only for length keep that reason.
            StillDeferred = RelabelUnpairedMinimumLength(Plan, StillDeferred);
            if (Cleanup.Passes.Count == 0)
            {
                // RemainingDeferred already holds the short lists, so appending
                // them again would count each cell twice. Finishing cells are
                // reported on their own and are not also deferred.
                DropFinishing(StillDeferred, Cleanup.Finishing);
                Plan.FinishingCells.AddRange(Cleanup.Finishing);
                RecordGuidanceDeferredWork(
                    Result,
                    Grid,
                    Plan,
                    StillDeferred,
                    CleanupCycleCount: 0,
                    AppendPlanShortLists: false);
                return Plan;
            }

            // Sweeps sit at the end, already in serpentine order. Later filtering
            // must not hand them to the travel reorder.
            HashSet<Pass> SweepPasses = SweepTail(Cleanup);
            Int32 HeadPassCount = Route.OrderedPasses.Count;
            List<Pass> OneSided;
            List<Int32> RemovedMain;
            List<Pass> StrippedMain = StripAllocatedCellsFromPasses(
                Route.OrderedPasses,
                Plan.Passes,
                Cleanup.CutCells,
                Cleanup.FillCells,
                Grid,
                out OneSided,
                out RemovedMain);
            // The side that stayed travels with the side cleanup already took.
            RouteSoilBalance.GiveRemainder(Cleanup.Passes, OneSided, Grid);
            if (Cleanup.Passes.Count == 0)
            {
                StrippedMain.AddRange(OneSided);
            }

            // Each route empties its bowl before the cleanup guidance is drawn.
            RouteSoilBalance.CloseBowls(StrippedMain, Grid, Cleanup.FillCells);
            RouteSoilBalance.CloseBowls(Cleanup.Passes, Grid);
            // A cleanup speck may join a main route that already passes it. That
            // changes the guided plan, so the whole route is sequenced again.
            List<Pass> Draft = new List<Pass>(StrippedMain);
            Draft.AddRange(Cleanup.Passes);
            HashSet<Pass> MainRefs = new HashSet<Pass>(StrippedMain);
            Double BowlBcy = Options.ScraperCapacityLcy / Math.Max(Options.SwellFactor, 1e-6);
            Double ReachM = SmallLoadRules.ReachMetres(
                Options.Optimization.MultiPassReachFt,
                Options.MinimumTurningDiameterFt);
            SpeckSettler.Settle(
                Draft,
                Grid,
                BowlBcy,
                ReachM,
                SmallLoadRules.LandPlaneMaxMoveM);
            Boolean MainChanged = false;
            foreach (Pass MainPass in StrippedMain)
            {
                if (!Draft.Contains(MainPass))
                {
                    MainChanged = true;
                    break;
                }
            }

            if ((Options.MinTripLoadPct > 0.0) || Options.ResidueSweep)
            {
                // The strip rebuilds a main haul from the cells cleanup left behind.
                // That remainder can sit under the floor. The first floor ran before
                // the strip, so the settled list is checked again before it is guided.
                PublishFloor.Outcome Late = PublishFloor.Apply(
                    Draft,
                    null,
                    Grid,
                    Options);
                NotePublishFloor(Result, Late, "after cleanup");
                if (!MainChanged)
                {
                    HashSet<Pass> StillPublished = new HashSet<Pass>(Draft);
                    foreach (Pass MainPass in StrippedMain)
                    {
                        if (!StillPublished.Contains(MainPass))
                        {
                            // A guided haul was replaced by a sliver and then removed.
                            // The courses already built do not match the list, so guide again.
                            MainChanged = true;
                            break;
                        }
                    }
                }

                if (Draft.Count == 0)
                {
                    DropFinishing(StillDeferred, Cleanup.Finishing);
                    Plan.FinishingCells.AddRange(Cleanup.Finishing);
                    RecordGuidanceDeferredWork(
                        Result,
                        Grid,
                        Plan,
                        StillDeferred,
                        CleanupCycleCount: 0,
                        AppendPlanShortLists: false);
                    return Plan;
                }
            }

            if (MainChanged)
            {
                GuidancePlanner.BuildResult Settled = GuideSettledRoute(
                    Result,
                    Draft,
                    Grid,
                    Field,
                    HeadingDeg,
                    Options,
                    Route.TotalDeadheadM,
                    PlannerProgress,
                    CancellationToken);
                Settled.FinishingCells.AddRange(Cleanup.Finishing);
                return Settled;
            }

            Cleanup.Passes.Clear();
            foreach (Pass Pass in Draft)
            {
                if (!MainRefs.Contains(Pass))
                {
                    Cleanup.Passes.Add(Pass);
                }
            }

            if (Cleanup.Passes.Count == 0)
            {
                DropFinishing(StillDeferred, Cleanup.Finishing);
                Plan.FinishingCells.AddRange(Cleanup.Finishing);
                RecordGuidanceDeferredWork(
                    Result,
                    Grid,
                    Plan,
                    StillDeferred,
                    CleanupCycleCount: 0,
                    AppendPlanShortLists: false);
                return Plan;
            }

            PinSweepTail(Cleanup, SweepPasses);
            Route CleanupRoute = RouteCleanupPasses(Cleanup, Options);
            // The sweep tail stays in serpentine order. Guidance joins those passes with Dubins.
            HaulBuilderOptions CleanupOptions = CloneOptions(Options);
            GuidancePlanner.BuildResult CleanupPlan = GuidancePlanner.Build(
                CleanupRoute,
                Grid,
                Field,
                HeadingDeg,
                CleanupOptions,
                Progress: PlannerProgress,
                Diagnostic: Message => Result.Messages.Add(Message),
                CancellationToken: CancellationToken);
            List<Pass> CombinedPasses = StrippedMain
                .Concat(CleanupRoute.OrderedPasses)
                .ToList();
            Double LinkDeadheadM = 0.0;
            if ((StrippedMain.Count > 0) && (CleanupRoute.OrderedPasses.Count > 0))
            {
                Pass LastMain = StrippedMain[StrippedMain.Count - 1];
                Pass FirstCleanup = CleanupRoute.OrderedPasses[0];
                Double Dx = FirstCleanup.CutStartXy.X - LastMain.FillEndXy.X;
                Double Dy = FirstCleanup.CutStartXy.Y - LastMain.FillEndXy.Y;
                LinkDeadheadM = Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }
            Route CombinedRoute = new Route(
                Enumerable.Range(0, CombinedPasses.Count).ToList(),
                CombinedPasses,
                Route.TotalDeadheadM + CleanupRoute.TotalDeadheadM + LinkDeadheadM);
            Result.Route = CombinedRoute;
            if (Result.PassResult != null)
            {
                Result.PassResult = new PassResult(
                    CombinedPasses,
                    Result.PassResult.Rounds,
                    Result.PassResult.UnmatchedCutBcy,
                    Result.PassResult.UnmatchedFillBcy);
            }

            GuidancePlanner.BuildResult Merged = GuidancePlanner.Concatenate(
                Plan,
                CleanupPlan,
                CombinedRoute,
                Grid,
                Field,
                HeadingDeg,
                Options,
                HeadPassCount,
                RemovedMain);
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Appended {0} end-of-job cleanup haul route(s) grouping deferred scraps by area ({1:F3} BCY).",
                CleanupRoute.OrderedPasses.Count,
                Cleanup.AssignedCutBcy));
            Result.CleanupRouteCount = CleanupRoute.OrderedPasses.Count;
            Result.CleanupRouteBcy = Cleanup.AssignedCutBcy;
            // Intent: the cleanup build is now the last build, so its count is
            // the number of passes that no route drives.
            Result.UnsequenceablePassCount =
                CleanupPlan.Passes.Count(PassPlan => PassPlan.DeferredEntirePass);
            StillDeferred.AddRange(BuildUnrecordedDeferred(Grid, CleanupPlan.Passes));
            DropFinishing(StillDeferred, Cleanup.Finishing);
            Merged.FinishingCells.AddRange(Cleanup.Finishing);
            RecordGuidanceDeferredWork(
                Result,
                Grid,
                CleanupPlan,
                StillDeferred,
                CleanupRoute.OrderedPasses.Count);
            return Merged;
        }

        /// <summary>
        /// Builds deferred entries for depth that one guidance build neither
        /// drove nor listed as deferred.
        /// </summary>
        /// <param name="Grid">Field grid for volume conversion.</param>
        /// <param name="Passes">Final pass plans of one guidance build.</param>
        /// <returns>One entry per unrecorded cell and side.</returns>
        static private List<HaulDeferredWork> BuildUnrecordedDeferred
            (
            Grid Grid,
            IReadOnlyList<LifecyclePlanner.PassPlan> Passes
            )
        {
            Double CutBcyPerDepthM = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillBcyPerDepthM = CutBcyPerDepthM * Grid.Compaction;
            List<HaulDeferredWork> Output = new List<HaulDeferredWork>();
            foreach (LifecyclePlanner.PassPlan PassPlan in Passes)
            {
                AppendShortDeferred(
                    Output,
                    HaulLaneBuilder.WorkKind.Cut,
                    PassPlan.CutUnrecordedCells,
                    CutBcyPerDepthM,
                    HaulDeferredWorkReasons.GUIDANCE_COVERAGE_OMITTED);
                AppendShortDeferred(
                    Output,
                    HaulLaneBuilder.WorkKind.Fill,
                    PassPlan.FillUnrecordedCells,
                    FillBcyPerDepthM,
                    HaulDeferredWorkReasons.GUIDANCE_COVERAGE_OMITTED);
            }
            return Output;
        }

        /// <summary>
        /// Removes deferred cell depths from main-job passes so cleanup cycles
        /// uniquely own that material. A side that would be left alone is returned
        /// so it can move with the soil cleanup already took.
        /// </summary>
        /// <param name="Passes">Main-job passes.</param>
        /// <param name="Plans">
        /// Guidance for each of those passes, in the same order. A pass loses what its own guidance
        /// left out. Another pass over the same cell still drives its share.
        /// </param>
        /// <param name="CutCells">Cut depths to strip.</param>
        /// <param name="FillCells">Fill depths to strip.</param>
        /// <param name="Grid">Field grid for rebuilt endpoints.</param>
        /// <param name="OneSided">
        /// Routes that kept only cut or only fill. Empty when both sides survived or both were stripped.
        /// </param>
        /// <param name="Removed">1-based numbers of the routes that are not returned, ascending.</param>
        /// <returns>Passes that still have both cut and fill.</returns>
        private static List<Pass> StripAllocatedCellsFromPasses
            (
            IReadOnlyList<Pass> Passes,
            IReadOnlyList<LifecyclePlanner.PassPlan> Plans,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells,
            Grid Grid,
            out List<Pass> OneSided,
            out List<Int32> Removed
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> CutRemaining =
                AggregateDepthByCell(CutCells);
            Dictionary<(Int32 Bx, Int32 By), Double> FillRemaining =
                AggregateDepthByCell(FillCells);
            Double CutBcyPerDepthM = Grid.AreaM2 * Constants.M3_TO_CY;
            List<Pass> Output = new List<Pass>();
            OneSided = new List<Pass>();
            Removed = new List<Int32>();
            // Each pass gives up its own omissions first. Only depth no plan claims is
            // then taken from whichever pass holds the cell.
            Boolean OwnersKnown = Plans.Count == Passes.Count;
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> CutLeft =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>(Passes.Count);
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> FillLeft =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>(Passes.Count);
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                CutLeft.Add(OwnersKnown
                    ? SubtractOwn(Passes[Index].CutCells, Plans[Index].CutShortOmittedCells, CutRemaining)
                    : Passes[Index].CutCells);
                FillLeft.Add(OwnersKnown
                    ? SubtractOwn(Passes[Index].FillCells, Plans[Index].FillShortOmittedCells, FillRemaining)
                    : Passes[Index].FillCells);
            }

            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> NextCut =
                    SubtractDepths(CutLeft[Index], CutRemaining);
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> NextFill =
                    SubtractDepths(FillLeft[Index], FillRemaining);
                if ((NextCut.Count == 0) && (NextFill.Count == 0))
                {
                    Removed.Add(Index + 1);
                    continue;
                }

                Double LoadBcy = NextCut.Sum(Entry => Entry.DepthM * CutBcyPerDepthM);
                Pass Rebuilt;
                if ((NextCut.Count == 0) || (NextFill.Count == 0))
                {
                    // BuildPass needs both ends. A one-sided scrap is not a route yet.
                    (Double X, Double Y) At = NextCut.Count > 0
                        ? Grid.CellCenterXy(NextCut[0].Cell.Bx, NextCut[0].Cell.By)
                        : Grid.CellCenterXy(NextFill[0].Cell.Bx, NextFill[0].Cell.By);
                    Rebuilt = new Pass(
                        NextCut, NextFill, LoadBcy, 0.0, At, At, At, At);
                    CopyRouteIdentity(Pass, Rebuilt);
                    List<Int32>? OneSidedPieces = SurvivingPieceIndexes(Pass, NextCut);
                    if (OneSidedPieces != null)
                    {
                        Rebuilt.KeepPieces(OneSidedPieces);
                    }
                    // The route this scrap is leaving is the one that last touched it.
                    if (Rebuilt.LastTouchedRoute <= 0)
                    {
                        Rebuilt.LastTouchedRoute = Index + 1;
                    }

                    // Cells removed for a later sweep are a new list. The old step did not write it.
                    BladeUpCap.RetagIfCutChanged(Pass, Rebuilt, Grid, "other (strip)");
                    OneSided.Add(Rebuilt);
                    Removed.Add(Index + 1);
                    continue;
                }

                List<Int32>? PieceOfCell = SurvivingPieceIndexes(Pass, NextCut);
                (Int32 Bx, Int32 By) BeforeFirst = NextCut.Count > 0
                    ? NextCut[0].Cell
                    : default;
                (Int32 Bx, Int32 By) BeforeLast = NextCut.Count > 0
                    ? NextCut[NextCut.Count - 1].Cell
                    : default;
                Int32 BeforeCount = NextCut.Count;
                Rebuilt = HaulBuilder.Passes.BuildPass(
                    Grid,
                    NextCut,
                    NextFill,
                    LoadBcy,
                    HaulBuilder.Obstacles.EMPTY_OBSTACLES,
                    Ordered: true);
                CopyRouteIdentity(Pass, Rebuilt);
                if ((PieceOfCell != null) && (BeforeCount >= 2) && (Rebuilt.CutCells.Count == BeforeCount)
                    && Rebuilt.CutCells[0].Cell.Equals(BeforeLast)
                    && Rebuilt.CutCells[Rebuilt.CutCells.Count - 1].Cell.Equals(BeforeFirst)
                    && !BeforeFirst.Equals(BeforeLast))
                {
                    PieceOfCell.Reverse();
                }

                if (PieceOfCell != null)
                {
                    // Cleanup took some cells. The pieces that remain are still the ones the planner chose.
                    Rebuilt.KeepPieces(PieceOfCell);
                }

                // A shorter list can open a fold the earlier plan did not have.
                BladeUpCap.RetagIfCutChanged(Pass, Rebuilt, Grid, "other (strip)");
                Output.Add(Rebuilt);
            }

            return Output;
        }

        /// <summary>
        /// Piece index of each cut cell that survived a depth subtraction, in that list's order.
        /// Null when the haul was not marked. The survivor list is the cells subtraction kept.
        /// </summary>
        /// <param name="Pass">Haul before the cells were stripped.</param>
        /// <param name="Surviving">Cut cells still on the haul, in the original drive order.</param>
        /// <returns>One piece index per surviving cell, or null when there is no mark to carry.</returns>
        private static List<Int32>? SurvivingPieceIndexes
            (
            Pass Pass,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Surviving
            )
        {
            if ((Pass == null) || (Pass.CutCells == null) || (Surviving == null)
                || (Pass.CutPieceEnds == null) || (Pass.CutPieceEnds.Count == 0)
                || (Pass.CutPieceEnds[Pass.CutPieceEnds.Count - 1] != Pass.CutCells.Count))
            {
                return null;
            }

            List<Int32> Indexes = new List<Int32>(Surviving.Count);
            Int32 Source = 0;
            Int32 Piece = 0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Surviving)
            {
                while ((Source < Pass.CutCells.Count)
                    && !Pass.CutCells[Source].Cell.Equals(Entry.Cell))
                {
                    Source += 1;
                }

                if (Source >= Pass.CutCells.Count)
                {
                    return null;
                }

                while ((Piece < Pass.CutPieceEnds.Count) && (Source >= Pass.CutPieceEnds[Piece]))
                {
                    Piece += 1;
                }

                if (Piece >= Pass.CutPieceEnds.Count)
                {
                    return null;
                }

                Indexes.Add(Piece);
                Source += 1;
            }

            return Indexes;
        }

        /// <summary>
        /// Counts hauls that still carry a cut-piece mark.
        /// The stamp is set when the mark is written, so a later clear is visible.
        /// </summary>
        /// <param name="When">Where in the pipeline the count was taken.</param>
        /// <param name="Passes">Hauls at that point.</param>
        /// <returns>One trace line.</returns>
        private static String CutPieceMarkMessage
            (
            String When,
            IReadOnlyList<Pass> Passes
            )
        {
            Int32 Marked = 0;
            Int32 Stamped = 0;
            if (Passes != null)
            {
                foreach (Pass Pass in Passes)
                {
                    if ((Pass != null) && (Pass.CutPieceEnds != null) && (Pass.CutPieceEnds.Count > 0))
                    {
                        Marked += 1;
                    }

                    if ((Pass != null) && (Pass.CutPieceStamp > 0))
                    {
                        Stamped += 1;
                    }
                }
            }

            Int32 Count = Passes == null ? 0 : Passes.Count;
            return String.Format(
                CultureInfo.InvariantCulture,
                "cut_piece_marks {0} {1} of {2} stamped {3}",
                When,
                Marked,
                Count,
                Stamped);
        }

        /// <summary>
        /// Copies the labels a rebuilt route must keep so a later balance warning
        /// still names the stage, the source, and the route that last held the soil.
        /// </summary>
        /// <param name="From">Route before the cells were stripped.</param>
        /// <param name="To">Route built from the cells that stayed.</param>
        private static void CopyRouteIdentity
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
            // The rebuilt trip kept the same cut cells, so the piece boundaries still apply.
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
            // The measurement label travels with the haul. A later edit replaces it.
            To.CutAssemblyStep = From.CutAssemblyStep;
            To.DecisionRunsRecorded = From.DecisionRunsRecorded;
            To.DecisionRunEnds = new List<(Int32 Bx, Int32 By)>(From.DecisionRunEnds);
        }

        /// <summary>Aggregates cell depths for destructive subtraction.</summary>
        /// <param name="Cells">Cell/depth entries.</param>
        /// <returns>Mutable remaining depth by cell.</returns>
        private static Dictionary<(Int32 Bx, Int32 By), Double> AggregateDepthByCell
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Output =
                new Dictionary<(Int32 Bx, Int32 By), Double>();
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

        /// <summary>Subtracts what one pass's own guidance left out.</summary>
        /// <param name="Cells">Cells of the pass.</param>
        /// <param name="Omitted">Cells its guidance did not drive.</param>
        /// <param name="Remaining">Depth still to strip from the whole job, mutated in place.</param>
        /// <returns>Cells the pass still drives.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> SubtractOwn
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Omitted,
            Dictionary<(Int32 Bx, Int32 By), Double> Remaining
            )
        {
            if (Omitted.Count == 0)
            {
                return Cells;
            }

            Dictionary<(Int32 Bx, Int32 By), Double> Own = AggregateDepthByCell(Omitted);
            foreach ((Int32 Bx, Int32 By) Cell in Own.Keys.ToList())
            {
                Remaining.TryGetValue(Cell, out Double WantedM);
                Own[Cell] = Math.Min(Own[Cell], WantedM);
            }

            Dictionary<(Int32 Bx, Int32 By), Double> Before = new Dictionary<(Int32 Bx, Int32 By), Double>(Own);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Output = SubtractDepths(Cells, Own);
            foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Entry in Before)
            {
                if (Entry.Value > 0.0)
                {
                    Remaining[Entry.Key] -= Entry.Value - Own[Entry.Key];
                }
            }

            return Output;
        }

        /// <summary>Subtracts remaining depths from a pass cell list.</summary>
        /// <param name="Cells">Original pass cells.</param>
        /// <param name="Remaining">Depth still to strip, mutated in place.</param>
        /// <returns>Cells with stripped depths removed or reduced.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> SubtractDepths
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Dictionary<(Int32 Bx, Int32 By), Double> Remaining
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Output =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!Remaining.TryGetValue(Entry.Cell, out Double RemoveM)
                    || (RemoveM <= Constants.NUMERIC_COMPARISON_TOLERANCE))
                {
                    Output.Add(Entry);
                    continue;
                }
                Double KeepM = Entry.DepthM - RemoveM;
                if (KeepM > Constants.NUMERIC_COMPARISON_TOLERANCE)
                {
                    Output.Add((Entry.Cell, KeepM));
                    Remaining[Entry.Cell] = 0.0;
                }
                else
                {
                    Remaining[Entry.Cell] = Math.Max(0.0, RemoveM - Entry.DepthM);
                }
            }
            return Output;
        }

        /// <summary>
        /// Gives unpaired short cells the reason the short-list append would have used.
        /// </summary>
        /// <param name="Plan">Guidance plan whose short lists name the cells.</param>
        /// <param name="Deferred">Deferred entries already built from those cells.</param>
        /// <returns>The same entries, with minimum-length cells relabeled.</returns>
        static private List<HaulDeferredWork> RelabelUnpairedMinimumLength
            (
            GuidancePlanner.BuildResult Plan,
            IReadOnlyList<HaulDeferredWork> Deferred
            )
        {
            // Intent: the cleanup ledger splits a short cell across layers, so
            // the leftover depth is not the depth stored on the short list.
            HashSet<(HaulLaneBuilder.WorkKind Kind, (Int32 Bx, Int32 By) Cell)>
                MinimumLength =
                new HashSet<(HaulLaneBuilder.WorkKind Kind, (Int32 Bx, Int32 By) Cell)>();
            foreach (LifecyclePlanner.PassPlan PassPlan in Plan.Passes)
            {
                if (PassPlan.DeferredEntirePass)
                {
                    continue;
                }
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry
                    in PassPlan.CutShortOmittedCells)
                {
                    MinimumLength.Add((HaulLaneBuilder.WorkKind.Cut, Entry.Cell));
                }
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry
                    in PassPlan.FillShortOmittedCells)
                {
                    MinimumLength.Add((HaulLaneBuilder.WorkKind.Fill, Entry.Cell));
                }
            }

            List<HaulDeferredWork> Output = new List<HaulDeferredWork>(Deferred.Count);
            foreach (HaulDeferredWork Entry in Deferred)
            {
                if ((Entry.Reason == HaulDeferredWorkReasons.GUIDANCE_SEQUENCE_FAILED)
                    && MinimumLength.Contains((Entry.Kind, Entry.Cell)))
                {
                    Output.Add(new HaulDeferredWork(
                        Entry.Kind,
                        Entry.Cell,
                        Entry.LayerIndex,
                        Entry.DepthM,
                        Entry.VolumeBcy,
                        HaulDeferredWorkReasons.BELOW_MINIMUM_WORK_LENGTH));
                    continue;
                }
                Output.Add(Entry);
            }
            return Output;
        }

        /// <summary>
        /// Records leftover guidance-deferred work after cleanup routes are built.
        /// </summary>
        /// <param name="Result">Pipeline result to update.</param>
        /// <param name="Grid">Field grid for volume conversion.</param>
        /// <param name="Plan">Guidance plan whose short omissions still count.</param>
        /// <param name="ExtraDeferred">Additional unpaired cleanup leftovers.</param>
        /// <param name="CleanupCycleCount">Number of appended cleanup routes.</param>
        /// <param name="AppendPlanShortLists">
        /// When false, the plan's short lists are not appended. The empty-cleanup
        /// branch already carries those cells in <paramref name="ExtraDeferred"/>.
        /// </param>
        static internal void RecordGuidanceDeferredWork
            (
            HaulBuilderResult Result,
            Grid Grid,
            GuidancePlanner.BuildResult Plan,
            IReadOnlyList<HaulDeferredWork> ExtraDeferred,
            Int32 CleanupCycleCount,
            Boolean AppendPlanShortLists = true
            )
        {
            Double CutBcyPerDepthM = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillBcyPerDepthM = CutBcyPerDepthM * Grid.Compaction;
            List<HaulDeferredWork> ShortDeferred = new List<HaulDeferredWork>();
            Int32 SequenceFailedPasses = 0;
            foreach (LifecyclePlanner.PassPlan PassPlan in Plan.Passes)
            {
                String Reason = PassPlan.DeferredEntirePass
                    ? HaulDeferredWorkReasons.GUIDANCE_SEQUENCE_FAILED
                    : HaulDeferredWorkReasons.BELOW_MINIMUM_WORK_LENGTH;
                if (PassPlan.DeferredEntirePass)
                {
                    SequenceFailedPasses += 1;
                }
                if (!AppendPlanShortLists)
                {
                    continue;
                }
                AppendShortDeferred(
                    ShortDeferred,
                    HaulLaneBuilder.WorkKind.Cut,
                    PassPlan.CutShortOmittedCells,
                    CutBcyPerDepthM,
                    Reason);
                AppendShortDeferred(
                    ShortDeferred,
                    HaulLaneBuilder.WorkKind.Fill,
                    PassPlan.FillShortOmittedCells,
                    FillBcyPerDepthM,
                    Reason);
            }
            ShortDeferred.AddRange(ExtraDeferred);
            if (ShortDeferred.Count == 0)
            {
                return;
            }

            List<HaulDeferredWork> Merged = new List<HaulDeferredWork>();
            if (Result.HaulOptimization != null)
            {
                Merged.AddRange(Result.HaulOptimization.DeferredWork);
            }
            Merged.AddRange(ShortDeferred);
            Double DeferredCutBcy = Merged
                .Where(Entry => Entry.Kind == HaulLaneBuilder.WorkKind.Cut)
                .Sum(Entry => Entry.VolumeBcy);
            Double DeferredFillBcy = Merged
                .Where(Entry => Entry.Kind == HaulLaneBuilder.WorkKind.Fill)
                .Sum(Entry => Entry.VolumeBcy);
            Double RequiredCutBcy = Result.DeferredWorkSummary?.RequiredCutBcy
                ?? Result.HaulOptimization?.PassResult.Passes.Sum(Pass => Pass.LoadBcy)
                ?? DeferredCutBcy;
            Double RequiredFillBcy = Result.DeferredWorkSummary?.RequiredFillBcy
                ?? RequiredCutBcy;
            if (Result.HaulOptimization != null)
            {
                HaulOptimizationResult Previous = Result.HaulOptimization;
                Result.HaulOptimization = new HaulOptimizationResult(
                    Previous.PassResult,
                    Previous.Axis,
                    Previous.CutLaneCount,
                    Previous.FillLaneCount,
                    Previous.TotalAssignedBcy,
                    DeferredCutBcy,
                    DeferredFillBcy,
                    Merged,
                    Previous.Validation,
                    Previous.PairRefinementSwaps,
                    Previous.PairRefinementBeforeM,
                    Previous.PairRefinementAfterM,
                    Previous.CompactPreflightFailures,
                    Previous.CompactOmittedCycles,
                    Previous.EdgeCompletionCycles,
                    Previous.EdgeOmittedCycles);
                Result.HaulOptimization.CopyClusterModeFrom(Previous);
            }
            Result.DeferredWorkSummary = HaulDeferredWorkSummary.Create(
                RequiredCutBcy,
                RequiredFillBcy,
                DeferredCutBcy,
                DeferredFillBcy,
                Merged);
            Double ShortCutBcy = ShortDeferred
                .Where(Entry => Entry.Kind == HaulLaneBuilder.WorkKind.Cut)
                .Sum(Entry => Entry.VolumeBcy);
            Double ShortFillBcy = ShortDeferred
                .Where(Entry => Entry.Kind == HaulLaneBuilder.WorkKind.Fill)
                .Sum(Entry => Entry.VolumeBcy);
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Deferred {0} guidance cell(s) after cleanup routing ({1:F3} BCY cut, {2:F3} BCY fill; {3} unsequenceable pass(es); {4} cleanup route(s)).",
                ShortDeferred.Count,
                ShortCutBcy,
                ShortFillBcy,
                SequenceFailedPasses,
                CleanupCycleCount));
        }

        /// <summary>
        /// Appends deferred entries for cells omitted from automatic guidance.
        /// </summary>
        /// <param name="Output">Deferred-work accumulator.</param>
        /// <param name="Kind">Cut or fill kind.</param>
        /// <param name="Cells">Omitted cell/depth entries.</param>
        /// <param name="BcyPerDepthM">Bank-volume conversion factor.</param>
        /// <param name="Reason">Stable deferral reason string.</param>
        private static void AppendShortDeferred
            (
            List<HaulDeferredWork> Output,
            HaulLaneBuilder.WorkKind Kind,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double BcyPerDepthM,
            String Reason
            )
        {
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }
                Output.Add(new HaulDeferredWork(
                    Kind,
                    Entry.Cell,
                    Index,
                    Entry.DepthM,
                    Entry.DepthM * BcyPerDepthM,
                    Reason));
            }
        }

        /// <summary>
        /// Builds one cut/fill guidance PNG for each of the first N routes.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>
        private static void BuildRouteGuidanceImages
            (
            HaulBuilderResult Result,
            Grid Grid,
            HaulBuilderOptions Options
            )
        {
            if (Options.RouteGuidanceImageCount <= 0)
            {
                return;
            }

            if (Result.LifecycleGuidance == null)
            {
                return;
            }

            Int32 PassCount = Result.Route?.OrderedPasses.Count ?? 0;
            if (PassCount <= 0)
            {
                return;
            }

            Int32 Take = Math.Min(Options.RouteGuidanceImageCount, PassCount);
            Double BladeM = Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER;
            List<Pass> Passes = Result.Route.OrderedPasses;
            for (Int32 RouteNumber = 1; RouteNumber <= Take; RouteNumber += 1)
            {
                String Key = String.Format(
                    CultureInfo.InvariantCulture,
                    "pair_{0:D4}",
                    RouteNumber);
                // Each sheet shows the ground this load is about to touch.
                Double[,] Ground = RouteSheetGround.Before(Grid, Passes, RouteNumber);
                Result.PngBytesByName[Key] =
                    Render.RenderConsecutiveRouteSequencePng(
                        Result.LifecycleGuidance,
                        Grid,
                        RouteNumber,
                        1,
                        BladeM,
                        Surface: Ground);
            }
        }

        /// <summary>
        /// Builds random PNGs of three consecutive routes with red cut and blue fill.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>
        private static void BuildRouteTriplets
            (
            HaulBuilderResult Result,
            Grid Grid,
            HaulBuilderOptions Options
            )
        {
            if (Options.RandomRouteTripletCount <= 0)
            {
                return;
            }

            if (Result.LifecycleGuidance == null)
            {
                return;
            }

            const Int32 ROUTES_PER_TRIPLET = 3;
            Int32 PassCount = Result.Route?.OrderedPasses.Count ?? 0;
            if (PassCount < ROUTES_PER_TRIPLET)
            {
                return;
            }

            Int32 MaximumStart = PassCount - ROUTES_PER_TRIPLET + 1;
            Int32 Take = Math.Min(Options.RandomRouteTripletCount, MaximumStart);
            Random Rng = new Random(HaulSettingConstants.RandomSeed);
            HashSet<Int32> Starts = new HashSet<Int32>();
            while (Starts.Count < Take)
            {
                Starts.Add(Rng.Next(1, MaximumStart + 1));
            }

            Double BladeM = Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER;
            List<Pass> Passes = Result.Route.OrderedPasses;
            foreach (Int32 Start in Starts.OrderBy(Value => Value))
            {
                Int32 End = Start + ROUTES_PER_TRIPLET - 1;
                String Key = String.Format(
                    CultureInfo.InvariantCulture,
                    "triplet_{0:D4}_{1:D4}",
                    Start,
                    End);
                // The triplet starts where those three loads find the field.
                Double[,] Ground = RouteSheetGround.Before(Grid, Passes, Start);
                Result.PngBytesByName[Key] =
                    Render.RenderConsecutiveRouteSequencePng(
                        Result.LifecycleGuidance,
                        Grid,
                        Start,
                        ROUTES_PER_TRIPLET,
                        BladeM,
                        Surface: Ground);
            }
        }

        /// <summary>
        /// Calculates pivot extra haul m.
        /// </summary>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="StaticObstacles">The static obstacles used by the operation.</param>
        /// <param name="ArmObstacles">The arm obstacles used by the operation.</param>
        /// <returns>The resulting pivot extra haul m.</returns>

        private static Double CalculatePivotExtraHaulM(
            Route Route,
            ObstacleField StaticObstacles,
            IReadOnlyDictionary<Int32, ObstacleField> ArmObstacles)
        {
            Double ExtraM = 0.0;
            for (Int32 Index = 0; Index < Route.OrderedPasses.Count; Index += 1)
            {
                Int32 RouteNumber = Index + 1;
                if (!ArmObstacles.TryGetValue(
                    RouteNumber, out ObstacleField? Field)
                    || (Field == null))
                {
                    continue;
                }
                Pass Pass = Route.OrderedPasses[Index];
                Double CombinedM = Field.PathLength(
                    Pass.CutEndXy, Pass.FillStartXy);
                Double StaticM = StaticObstacles.Active
                    ? StaticObstacles.PathLength(
                        Pass.CutEndXy, Pass.FillStartXy)
                    : SegmentDistance(
                        Pass.CutEndXy, Pass.FillStartXy);
                ExtraM += Math.Max(0.0, CombinedM - StaticM);
            }
            return ExtraM;
        }

        /// <summary>
        /// Executes the segment distance operation.
        /// </summary>
        /// <param name="First">The first used by the operation.</param>
        /// <param name="Second">The second used by the operation.</param>
        /// <returns>The resulting segment distance.</returns>

        private static Double SegmentDistance(
            (Double X, Double Y) First,
            (Double X, Double Y) Second)
        {
            Double Dx = Second.X - First.X;
            Double Dy = Second.Y - First.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>
        /// Builds pair samples.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Points">The points used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void BuildPairSamples
            (
            HaulBuilderResult Result,
            Grid Grid,
            IReadOnlyList<GuidancePoint> Points,
            HaulBuilderOptions Options
            )
        {
            // Random single-pair PNGs mirror make_pair_images.py for operator-facing cut/haul/fill diagrams.
            if (Options.RandomRouteImageCount <= 0)
            {
                return;
            }

            Dictionary<Int32, List<GuidancePoint>> ByPass = new Dictionary<Int32, List<GuidancePoint>>();
            for (Int32 Iter = 0; Iter < Points.Count; Iter += 1)
            {
                GuidancePoint Point = Points[Iter];
                if (!ByPass.TryGetValue(Point.PassNo, out List<GuidancePoint>? Bucket))
                {
                    Bucket = new List<GuidancePoint>();
                    ByPass[Point.PassNo] = Bucket;
                }

                Bucket.Add(Point);
            }

            List<Int32> Usable = new List<Int32>();
            foreach (KeyValuePair<Int32, List<GuidancePoint>> Entry in ByPass)
            {
                Boolean HasCut = Entry.Value.Any(Point => Point.Action == "CUT");
                Boolean HasFill = Entry.Value.Any(Point => Point.Action == "FILL");
                if (HasCut && HasFill)
                {
                    Usable.Add(Entry.Key);
                }
            }

            if (Usable.Count <= 0)
            {
                return;
            }

            Int32 Take = Math.Min(Options.RandomRouteImageCount, Usable.Count);
            Random Rng = new Random(HaulSettingConstants.RandomSeed);
            List<Int32> Pool = new List<Int32>(Usable);
            for (Int32 Iter = 0; Iter < Pool.Count; Iter += 1)
            {
                Int32 Swap = Iter + Rng.Next(Pool.Count - Iter);
                (Pool[Iter], Pool[Swap]) = (Pool[Swap], Pool[Iter]);
            }

            List<Int32> Chosen = Pool.Take(Take).OrderBy(Value => Value).ToList();
            Double BladeM = (Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER);
            for (Int32 Iter = 0; Iter < Chosen.Count; Iter += 1)
            {
                Int32 PassNo = Chosen[Iter];
                String Key = String.Format(CultureInfo.InvariantCulture, "pair_{0:D4}", PassNo);
                Result.PngBytesByName[Key] = Render.RenderSinglePairPng(Grid, ByPass[PassNo], BladeM);
            }
        }

        /// <summary>
        /// Builds timing and metrics.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="PassResult">The pass result used by the operation.</param>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="HeadingDeg">Direction in degrees.</param>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void BuildTimingAndMetrics
            (
            HaulBuilderResult Result,
            Grid Grid,
            PassResult PassResult,
            Route Route,
            Double HeadingDeg,
            HaulBuilderOptions Options
            )
        {
            // KPI calculations mirror CLI printouts so API and CLI users see identical operational metrics.
            TimeParams Params = new TimeParams(
                Options.CutSpeedMph,
                Options.LoadedTravelSpeedMph,
                Options.FillSpeedMph,
                Options.UnloadedTravelSpeedMph,
                Options.AccelerationTimeS,
                Options.DecelerationTimeS,
                Options.FieldEfficiency,
                Options.TurnSpeedMph);
            TimeResult Time = Timemodel.EstimateTime(Grid, Route, Params);
            Result.TimeResult = Time;

            Double MovedBcy = 0.0;
            for (Int32 Iter = 0; Iter < PassResult.Passes.Count; Iter += 1)
            {
                Pass Pass = PassResult.Passes[Iter];
                MovedBcy += Pass.LoadBcy;
            }

            Int32 Valid = 0;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (Grid.Valid[By, Bx]) Valid += 1;
                }
            }

            Double AreaAc = ((Valid * Grid.AreaM2) / M2_PER_ACRE);
            Double DeterministicH = Result.DetailedGuidanceTime != null
                ? (Result.DetailedGuidanceTime.MotionSeconds
                    + Result.DetailedGuidanceTime.EventSeconds) / Constants.SECONDS_PER_HOUR
                : (Time.TotalTimeS - Time.OtherTimeS) / Constants.SECONDS_PER_HOUR;
            Double ScheduledH = Result.DetailedGuidanceTime != null
                ? Result.DetailedGuidanceTime.TotalSeconds / Constants.SECONDS_PER_HOUR
                : Time.TotalTimeS / Constants.SECONDS_PER_HOUR;
            Double DeterministicMoveRate = DeterministicH > 0.0
                ? MovedBcy / DeterministicH
                : 0.0;
            Double ScheduledMoveRate = ScheduledH > 0.0
                ? MovedBcy / ScheduledH
                : 0.0;
            Double GoldenAchievementPercent =
                100.0 * DeterministicMoveRate
                    / Constants.GOLDEN_MOVE_RATE_BCY_PER_HOUR;
            Double AvgMoveYd = PassResult.Passes.Count > 0 ? ((Time.HaulingDistM / PassResult.Passes.Count) / METERS_PER_YARD) : 0.0;
            Result.Metrics = new HaulAnalysisMetrics
            {
                ValidAreas = Valid,
                FieldAreaAcres = AreaAc,
                MoveVolumeBcy = MovedBcy,
                DeterministicHours = DeterministicH,
                ScheduledHours = ScheduledH,
                DeterministicMoveRateBcyPerHour = DeterministicMoveRate,
                ScheduledMoveRateBcyPerHour = ScheduledMoveRate,
                MoveVolumeBcyPerAcre = AreaAc > 0.0
                    ? MovedBcy / AreaAc
                    : 0.0,
                GoldenMoveRateTargetBcyPerHour =
                    Constants.GOLDEN_MOVE_RATE_BCY_PER_HOUR,
                GoldenMoveRateAchievementPercent = GoldenAchievementPercent,
                MeetsGoldenMoveRateTarget = DeterministicMoveRate
                    >= Constants.GOLDEN_MOVE_RATE_BCY_PER_HOUR,
                AreaRateAcresPerHour = ScheduledH > 0.0
                    ? AreaAc / ScheduledH
                    : 0.0,
                AverageMoveDistanceYards = AvgMoveYd,
                LaneAxisHeadingDeg = HeadingDeg,
                PivotExtraHaulM = Result.PivotExtraHaulM,
                PivotAddedTimeS = Result.PivotAddedTimeS,
                ManualCleanupBcy = Result.DeferredWorkSummary?.ManualCleanupBcy
                    ?? 0.0,
                DeferredCutBcy = Result.DeferredWorkSummary?.DeferredCutBcy
                    ?? PassResult.UnmatchedCutBcy,
                DeferredFillBcy = Result.DeferredWorkSummary?.DeferredFillBcy
                    ?? PassResult.UnmatchedFillBcy,
            };
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Productivity: {0:F1} BCY/deterministic guidance hour versus {1:F1} golden target ({2:F1}%); scheduled productivity={3:F1} BCY/h; automatic volume={4:F1} BCY/acre.",
                DeterministicMoveRate,
                Constants.GOLDEN_MOVE_RATE_BCY_PER_HOUR,
                GoldenAchievementPercent,
                ScheduledMoveRate,
                Result.Metrics.MoveVolumeBcyPerAcre));
            AttachDieselEstimate(Result, Grid, PassResult, Options);
        }

        /// <summary>
        /// Prices diesel from the driving hours already on the result.
        /// The field-efficiency gap is left out: the engine is off when the tractor is not driving.
        /// </summary>
        /// <param name="Result">Run that receives the estimate.</param>
        /// <param name="Grid">Elevations for the optional haul grade. Null leaves the grade at zero.</param>
        /// <param name="PassResult">Cycles used for mean bowl load and grade.</param>
        /// <param name="Options">Tractor inputs. No estimate is attached when they are unset.</param>
        private static void AttachDieselEstimate
            (
            HaulBuilderResult Result,
            Grid? Grid,
            PassResult PassResult,
            HaulBuilderOptions Options
            )
        {
            if ((Options.Diesel == null) || !DieselCost.RequestsEstimate(Options.Diesel))
            {
                return;
            }

            // Guidance hours include the grade pass. The speed model does not.
            DieselCost.PhaseHours Hours = Result.DetailedGuidanceTime != null
                ? DieselCost.HoursFromGuidance(Result.DetailedGuidanceTime.PhaseSeconds)
                : DieselCost.HoursFromTimeModel(Result.TimeResult);
            DieselOptions Diesel = Options.Diesel;
            List<DieselCost.Cycle> Cycles = new List<DieselCost.Cycle>();
            DieselCost.Cycle? Average = BuildAverageDieselCycle(
                Diesel, Result.TimeResult, PassResult, Grid);
            if (Average != null)
            {
                Cycles.Add(Average);
            }

            DieselCost.Result Priced = DieselCost.Estimate(new DieselCost.Request
            {
                MaxFuelGalPerHour = Diesel.MaxFuelGalPerHour.GetValueOrDefault(),
                MaxDrawbarHp = Diesel.MaxDrawbarHp.GetValueOrDefault(),
                PricePerGallon = Diesel.PricePerGallon.GetValueOrDefault(),
                LoadingHours = Hours.LoadingHours,
                HaulingHours = Hours.HaulingHours,
                DumpingHours = Hours.DumpingHours,
                GradingHours = Hours.GradingHours,
                ReturningHours = Hours.ReturningHours,
                IdleHours = Diesel.IdleHours,
                EmptyRigWeightLb = Diesel.EmptyRigWeightLb,
                LoadFactorLoad = Diesel.LoadFactorLoad,
                LoadFactorHaul = Diesel.LoadFactorHaul,
                LoadFactorDump = Diesel.LoadFactorDump,
                LoadFactorGrade = Diesel.LoadFactorGrade,
                LoadFactorReturn = Diesel.LoadFactorReturn,
                SoilCondition = Diesel.SoilCondition,
                RollingResistanceOverride = Diesel.RollingResistance,
                SoilDensityLbPerBcy = Diesel.SoilDensityLbPerBcy,
                ReducedThrottleLoad = Diesel.ReducedThrottleLoad,
                ReducedThrottleHaul = Diesel.ReducedThrottleHaul,
                ReducedThrottleDump = Diesel.ReducedThrottleDump,
                ReducedThrottleGrade = Diesel.ReducedThrottleGrade,
                ReducedThrottleReturn = Diesel.ReducedThrottleReturn,
                Cycles = Cycles,
            });
            Result.DieselEstimate = Priced;
            if (Priced.Blocked)
            {
                for (Int32 Index = 0; Index < Priced.Warnings.Count; Index += 1)
                {
                    Result.Messages.Add("Diesel: " + Priced.Warnings[Index]);
                }

                return;
            }

            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Diesel: {0:F1} gal, {1:F1} gal/h ({2:F0}% of max), ${3:F2}.",
                Priced.TotalGallons,
                Priced.AverageFuelGalPerHour,
                Priced.AverageLoadPercent,
                Priced.TotalCost));
            Result.Messages.Add(
                "Diesel assumptions: " + String.Join("; ", Priced.Assumptions));
            for (Int32 Index = 0; Index < Priced.Warnings.Count; Index += 1)
            {
                Result.Messages.Add("Diesel: " + Priced.Warnings[Index]);
            }
        }

        /// <summary>
        /// Builds one average cycle when the caller gave an empty rig weight
        /// and the speed model has a haul or a return.
        /// </summary>
        /// <param name="Diesel">Weight and density inputs.</param>
        /// <param name="Time">Aggregate haul and return distance and time.</param>
        /// <param name="PassResult">Bowl loads and cell lists.</param>
        /// <param name="Grid">Existing ground, used for the haul grade.</param>
        /// <returns>The average cycle, or null when pull cannot be calculated.</returns>
        private static DieselCost.Cycle? BuildAverageDieselCycle
            (
            DieselOptions Diesel,
            TimeResult? Time,
            PassResult PassResult,
            Grid? Grid
            )
        {
            if (!Diesel.EmptyRigWeightLb.HasValue || (Time == null))
            {
                return null;
            }

            Double VolumeSum = 0.0;
            Int32 VolumeCount = 0;
            for (Int32 Index = 0; Index < PassResult.Passes.Count; Index += 1)
            {
                Double LoadBcy = PassResult.Passes[Index].LoadBcy;
                if (!Double.IsFinite(LoadBcy) || (LoadBcy < 0.0))
                {
                    continue;
                }

                VolumeSum += LoadBcy;
                VolumeCount += 1;
            }

            if (VolumeCount == 0)
            {
                return null;
            }

            Double? Grade = Grid == null ? null : MeanHaulGrade(Grid, PassResult);
            return DieselCost.AverageCycle(
                Time.HaulingDistM / Constants.FEET_TO_METERS,
                Time.HaulingTimeS / Constants.SECONDS_PER_HOUR,
                Time.ReturningDistM / Constants.FEET_TO_METERS,
                Time.ReturningTimeS / Constants.SECONDS_PER_HOUR,
                VolumeSum / VolumeCount,
                Grade);
        }

        /// <summary>
        /// Distance-weighted rise over run from cut cells to fill cells.
        /// </summary>
        /// <param name="Grid">Existing ground elevations in metres.</param>
        /// <param name="PassResult">Cycles with a haul length and cell lists.</param>
        /// <returns>The grade, or null when no cycle has both ends.</returns>
        private static Double? MeanHaulGrade
            (
            Grid Grid,
            PassResult PassResult
            )
        {
            Double Weighted = 0.0;
            Double Weight = 0.0;
            for (Int32 Index = 0; Index < PassResult.Passes.Count; Index += 1)
            {
                Pass Pass = PassResult.Passes[Index];
                if (Pass.HaulDistanceM <= 0.0)
                {
                    continue;
                }

                if (!TryMeanElevationM(Grid, Pass.CutCells, out Double CutM)
                    || !TryMeanElevationM(Grid, Pass.FillCells, out Double FillM))
                {
                    continue;
                }

                // Positive grade is uphill while loaded. Metres cancel in the ratio.
                Double Grade = (FillM - CutM) / Pass.HaulDistanceM;
                Weighted += Grade * Pass.HaulDistanceM;
                Weight += Pass.HaulDistanceM;
            }

            if (Weight <= 0.0)
            {
                return null;
            }

            return Weighted / Weight;
        }

        /// <summary>
        /// Mean existing elevation of a cell list.
        /// </summary>
        /// <param name="Grid">Existing ground.</param>
        /// <param name="Cells">Cells owned by one end of a cycle.</param>
        /// <param name="MeanM">Mean elevation in metres.</param>
        /// <returns>False when no cell has a finite elevation.</returns>
        private static Boolean TryMeanElevationM
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            out Double MeanM
            )
        {
            Double Sum = 0.0;
            Int32 Count = 0;
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                (Int32 Bx, Int32 By) Cell = Cells[Index].Cell;
                if ((Cell.By < 0)
                    || (Cell.Bx < 0)
                    || (Cell.By >= Grid.Height)
                    || (Cell.Bx >= Grid.Width))
                {
                    continue;
                }

                Double ElevationM = Grid.Existing[Cell.By, Cell.Bx];
                if (!Double.IsFinite(ElevationM))
                {
                    continue;
                }

                Sum += ElevationM;
                Count += 1;
            }

            if (Count == 0)
            {
                MeanM = 0.0;
                return false;
            }

            MeanM = Sum / Count;
            return true;
        }

        /// <summary>
        /// Builds animations.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void BuildAnimations
            (
            HaulBuilderResult Result,
            Grid Grid,
            Route Route,
            HaulBuilderOptions Options
            )
        {
            // Base leveling animation can be emitted as per-frame PNGs and/or one GIF.
            Boolean NeedAnimation = Options.IncludeAnimationGif
                || Options.IncludeAnimationFrames;
            if (!NeedAnimation) return;
            Animate.AnimationPayload Payload = Animate.AnimateLeveling(
                Grid, Route.OrderedPasses, HaulSettingConstants.AnimationStride,
                HaulSettingConstants.AnimationPixelsPerCell, 80, Options.AnimationMode);
            if (Options.IncludeAnimationGif && (Payload.GifBytes is not null))
                Result.AnimationGifBytes = Payload.GifBytes;
            if (!Options.IncludeAnimationFrames) return;
            for (Int32 Iter = 0; Iter < Payload.FramePngBytes.Count; Iter += 1)
            {
                Result.PngBytesByName[String.Format(CultureInfo.InvariantCulture, "animation_frame_{0:D5}", Iter)] = Payload.FramePngBytes[Iter];
            }
        }

        /// <summary>
        /// Builds pivot.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Route">The route used by the operation.</param>
        /// <param name="Obstacles">The obstacles used by the operation.</param>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void BuildPivot
            (
            HaulBuilderResult Result,
            Grid Grid,
            Route Route,
            ObstacleField Obstacles,
            HaulBuilderOptions Options
            )
        {
            // Pivot stage is optional and includes both static schedule artifacts and optional animation.
            if (!Options.EnablePivot)
            {
                return;
            }

            Pivot.Grid PivotGrid = ToPivotGrid(Grid);
            List<Pivot.Pass> PivotPasses = ToPivotPasses(Route.OrderedPasses);
            Pivot.ObstacleField PivotObstacles = ToPivotObstacleField(Obstacles);
            (Double X, Double Y)? PivotCenter = ResolvePivotCenter(
                Result, Grid, Options.PivotCenter);
            Pivot.PivotGeometry Geometry = Pivot.ComputePivotGeometry(
                PivotGrid,
                Options.PivotWheelbaseFt,
                Options.PivotClearanceFt,
                PivotCenter);
            Pivot.PivotPlan Plan = Pivot.PlanPivot(PivotGrid, PivotPasses, Geometry, 720, Options.PivotMoveCost);
            Dictionary<Int32, Pivot.ObstacleField> Arm = Pivot.BuildArmObstacles(Geometry, Plan, PivotObstacles, ((Options.EquipmentWidthFt * Constants.FEET_TO_METERS) / 2.0));
            (Int32 Routed, Double ExtraHaulM, Int32 UnderArm, _) =
                Pivot.PivotDetourStats(PivotPasses, Arm);
            Result.PivotGeometry = Geometry;
            Result.PivotPlan = Plan;
            Result.ArmObstacles = Arm;
            Result.PivotExtraHaulM = ExtraHaulM;
            Result.PivotCsvData = Pivot.WritePivotCsv(Plan);
            Result.CsvTextByName["pivot"] = BuildPivotCsv(Result.PivotCsvData);
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Pivot schedule selected {0} position(s), {1} move(s), {2} loaded-haul detour candidate(s), and {3} work-under-arm conflict(s).",
                Plan.Positions.Count,
                Plan.MoveCount,
                Routed,
                UnderArm));

            String PivotDir = Path.Combine(Path.GetTempPath(), "haulbuilder_pivot_png_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(PivotDir);
            try
            {
                List<String> Paths = Pivot.RenderPivotPngs(
                    PivotGrid, PivotPasses, Plan, PivotDir,
                    Options.PivotMode, Options.PivotPixelsPerCell);
                foreach (String PathItem in Paths)
                {
                    String Name = Path.GetFileNameWithoutExtension(PathItem);
                    Result.PivotPngBytesByName[Name] = File.ReadAllBytes(PathItem);
                }
            }
            finally
            {
                try
                {
                    Directory.Delete(PivotDir, true);
                }
                catch (IOException)
                {
                    // Best-effort cleanup only.
                }
                catch (UnauthorizedAccessException)
                {
                    // Best-effort cleanup only.
                }
            }

            if (Options.IncludePivotAnimationGif
                || Options.IncludePivotAnimationFrames)
            {
                Animate.AnimationPayload Payload = Animate.AnimatePivotLeveling(
                    Grid,
                    Route.OrderedPasses,
                    Plan,
                    Options.PivotAnimationStride,
                    Options.PivotPixelsPerCell,
                    Options.PivotMode);
                if (Options.IncludePivotAnimationGif)
                    Result.PivotAnimationGifBytes = Payload.GifBytes;
                if (!Options.IncludePivotAnimationFrames) return;
                for (Int32 Iter = 0; Iter < Payload.FramePngBytes.Count; Iter += 1)
                {
                    Result.PivotPngBytesByName[String.Format(CultureInfo.InvariantCulture, "pivot_animation_frame_{0:D5}", Iter)] = Payload.FramePngBytes[Iter];
                }
            }
        }

        /// <summary>
        /// Executes the to pivot grid operation.
        /// </summary>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <returns>The resulting to pivot grid.</returns>

        private static Pivot.Grid ToPivotGrid
            (
            Grid Grid
            )
        {
            // Adapt top-level grid into Pivot's nested grid DTO.
            return new Pivot.Grid(Grid.GridSizeM, Grid.MinX, Grid.MinY, Grid.Zone, Grid.IsNorthern, Grid.Existing, Grid.Target, Grid.Valid);
        }

        /// <summary>
        /// Resolves pivot center.
        /// </summary>
        /// <param name="Result">The result used by the operation.</param>
        /// <param name="Grid">Field grid used by the operation.</param>
        /// <param name="Specification">The specification used by the operation.</param>
        /// <returns>The resulting pivot center.</returns>

        private static (Double X, Double Y)? ResolvePivotCenter(
            HaulBuilderResult Result,
            Grid Grid,
            String? Specification)
        {
            if (String.IsNullOrWhiteSpace(Specification)) return null;
            String[] Parts = Specification.Split(',');
            if ((Parts.Length != 2)
                || !Double.TryParse(
                    Parts[0].Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out Double Lat)
                || !Double.TryParse(
                    Parts[1].Trim(), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out Double Lon))
            {
                throw new ArgumentException(
                    "PivotCenter must be formatted as lat,lon.",
                    nameof(Specification));
            }
            UtmCoord Center = Agd.UtmFromLatlon(Lat, Lon);
            if ((Center.Zone != Grid.Zone)
                || (Center.IsNorthern != Grid.IsNorthern))
            {
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "Pivot center projects to UTM zone {0}{1}, while the field uses {2}{3}; continuing with projected coordinates.",
                    Center.Zone,
                    Center.IsNorthern ? "N" : "S",
                    Grid.Zone,
                    Grid.IsNorthern ? "N" : "S"));
            }
            return (Center.Easting, Center.Northing);
        }

        /// <summary>
        /// Executes the to pivot passes operation.
        /// </summary>
        /// <param name="Passes">The passes used by the operation.</param>
        /// <returns>The resulting to pivot passes.</returns>

        private static List<Pivot.Pass> ToPivotPasses
            (
            IReadOnlyList<Pass> Passes
            )
        {
            // Convert pass tuple cells into Pivot.PassCell sequences.
            List<Pivot.Pass> Out = new List<Pivot.Pass>();
            for (Int32 Iter = 0; Iter < Passes.Count; Iter += 1)
            {
                List<Pivot.PassCell> Cut = new List<Pivot.PassCell>();
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Passes[Iter].CutCells)
                {
                    Cut.Add(new Pivot.PassCell(Entry.Cell.Bx, Entry.Cell.By, Entry.DepthM));
                }

                List<Pivot.PassCell> Fill = new List<Pivot.PassCell>();
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Passes[Iter].FillCells)
                {
                    Fill.Add(new Pivot.PassCell(Entry.Cell.Bx, Entry.Cell.By, Entry.DepthM));
                }

                Out.Add(new Pivot.Pass(Cut, Fill, Passes[Iter].CutEndXy, Passes[Iter].FillStartXy));
            }

            return Out;
        }

        /// <summary>
        /// Executes the to pivot obstacle field operation.
        /// </summary>
        /// <param name="Obstacles">The obstacles used by the operation.</param>
        /// <returns>The resulting to pivot obstacle field.</returns>

        private static Pivot.ObstacleField ToPivotObstacleField
            (
            ObstacleField Obstacles
            )
        {
            // Rebuild Pivot obstacle geometry from top-level obstacle zones.
            if (!Obstacles.Active)
            {
                return Pivot.ObstacleField.EMPTY_OBSTACLES;
            }

            List<Pivot.ExclusionZone> Zones = new List<Pivot.ExclusionZone>();
            foreach (ExclusionZone Zone in Obstacles.Zones)
            {
                Zones.Add(new Pivot.ExclusionZone(Zone.Ring, Zone.BufferRing));
            }

            return Pivot.ObstacleField.FromZones(Zones);
        }

        /// <summary>
        /// Executes the to guidance obstacle fields operation.
        /// </summary>
        /// <param name="Obstacles">The obstacles used by the operation.</param>
        /// <returns>The resulting to guidance obstacle fields.</returns>

        private static Dictionary<Int32, ObstacleField>?
            ToGuidanceObstacleFields
            (
            Dictionary<Int32, Pivot.ObstacleField>? Obstacles
            )
        {
            if ((Obstacles == null) || (Obstacles.Count == 0)) return null;
            Dictionary<Pivot.ObstacleField, ObstacleField> Cache =
                new Dictionary<Pivot.ObstacleField, ObstacleField>();
            Dictionary<Int32, ObstacleField> Result =
                new Dictionary<Int32, ObstacleField>();
            foreach (KeyValuePair<Int32, Pivot.ObstacleField> Entry in Obstacles)
            {
                if (!Cache.TryGetValue(Entry.Value, out ObstacleField? Field))
                {
                    List<ExclusionZone> Zones = new List<ExclusionZone>();
                    foreach (Pivot.ExclusionZone Zone in Entry.Value.Zones)
                    {
                        List<(Double X, Double Y)> Ring =
                            new List<(Double X, Double Y)>(Zone.Ring);
                        List<(Double X, Double Y)> BufferRing =
                            new List<(Double X, Double Y)>(Zone.BufferRing);
                        Zones.Add(new ExclusionZone(
                            Ring,
                            BufferRing,
                            Zone.BBox));
                    }
                    Field = ObstacleField.FromZones(Zones);
                    Cache[Entry.Value] = Field;
                }
                Result[Entry.Key] = Field;
            }
            return Result;
        }

        /// <summary>
        /// Executes the parse polygon specs operation.
        /// </summary>
        /// <param name="Specs">The specs used by the operation.</param>
        /// <returns>The resulting parse polygon specs.</returns>

        private static List<List<(Double Lat, Double Lon)>> ParsePolygonSpecs
            (
            IReadOnlyList<String> Specs
            )
        {
            // Parsing follows the CLI grammar: repeated flag, each as lat,lon pairs separated by semicolons.
            List<List<(Double Lat, Double Lon)>> Rings = new List<List<(Double Lat, Double Lon)>>();
            for (Int32 Iter = 0; Iter < Specs.Count; Iter += 1)
            {
                String Spec = Specs[Iter];
                List<(Double Lat, Double Lon)> Ring = new List<(Double Lat, Double Lon)>();
                String[] Chunks = Spec.Replace("\n", ";", StringComparison.Ordinal).Split(';', StringSplitOptions.RemoveEmptyEntries);
                for (Int32 C = 0; C < Chunks.Length; C += 1)
                {
                    String[] Parts = Chunks[C].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (Parts.Length != 2)
                    {
                        throw new ArgumentException($"Invalid exclusion vertex '{Chunks[C]}'. Expected 'lat,lon'.");
                    }

                    Ring.Add((Double.Parse(Parts[0], CultureInfo.InvariantCulture), Double.Parse(Parts[1], CultureInfo.InvariantCulture)));
                }

                if (Ring.Count < 3) throw new ArgumentException("Exclusion polygon needs at least 3 vertices.");
                Rings.Add(Ring);
            }

            return Rings;
        }

        /// <summary>
        /// Builds zone csv.
        /// </summary>
        /// <param name="Steps">The steps used by the operation.</param>
        /// <returns>The resulting zone csv.</returns>

        private static String BuildZoneCsv
            (
            IReadOnlyList<ZoneStep> Steps
            )
        {
            // CSV building in-memory replaces filesystem writes while keeping parity with Python column order.
            StringBuilder Sb = new StringBuilder();
            Sb.AppendLine("work_order,zone_id,compass,loads,moved_bcy,easting_m,northing_m,lat,lon,first_pass,last_pass,mean_pass");
            for (Int32 Iter = 0; Iter < Steps.Count; Iter += 1)
            {
                dynamic S = Steps[Iter];
                Sb.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F1},{5:F2},{6:F2},{7:F7},{8:F7},{9},{10},{11:F0}", (Int32)S.WorkOrder, (Int32)S.ZoneId, (String)S.Compass, (Int32)S.NLoads, (Double)S.TotalBcy, (Double)S.Easting, (Double)S.Northing, (Double)S.Lat, (Double)S.Lon, (Int32)S.FirstPass, (Int32)S.LastPass, (Double)S.MeanPass);
                Sb.AppendLine();
            }

            return Sb.ToString();
        }

        /// <summary>
        /// Builds pairs csv.
        /// </summary>
        /// <param name="Pairs">The pairs used by the operation.</param>
        /// <param name="Field">The field used by the operation.</param>
        /// <returns>The resulting pairs csv.</returns>

        private static String BuildPairsCsv
            (
            IReadOnlyList<CutFillPair> Pairs,
            AgdField Field
            )
        {
            // Pair CSV mirrors the Python writer while remaining pure in-memory.
            StringBuilder Sb = new StringBuilder();
            Sb.AppendLine("order,load_bcy,haul_m,total_cut_bcy_before,total_fill_bcy_before,route_time_s,cut_start_lat,cut_start_lon,cut_end_lat,cut_end_lon,fill_start_lat,fill_start_lon,fill_end_lat,fill_end_lon");
            for (Int32 Iter = 0; Iter < Pairs.Count; Iter += 1)
            {
                CutFillPair P = Pairs[Iter];
                (Double CsLat, Double CsLon) = Agd.LatLonFromUtm(P.CutStartXy.X, P.CutStartXy.Y, Field.Zone, Field.IsNorthern);
                (Double CeLat, Double CeLon) = Agd.LatLonFromUtm(P.CutEndXy.X, P.CutEndXy.Y, Field.Zone, Field.IsNorthern);
                (Double FsLat, Double FsLon) = Agd.LatLonFromUtm(P.FillStartXy.X, P.FillStartXy.Y, Field.Zone, Field.IsNorthern);
                (Double FeLat, Double FeLon) = Agd.LatLonFromUtm(P.FillEndXy.X, P.FillEndXy.Y, Field.Zone, Field.IsNorthern);
                Sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0},{1:F2},{2:F1},{3:F2},{4:F2},{5:F1},{6:F7},{7:F7},{8:F7},{9:F7},{10:F7},{11:F7},{12:F7},{13:F7}",
                    P.Order,
                    P.LoadBcy,
                    P.HaulDistanceM,
                    P.TotalCutBcyBefore,
                    P.TotalFillBcyBefore,
                    P.RouteTimeS,
                    CsLat,
                    CsLon,
                    CeLat,
                    CeLon,
                    FsLat,
                    FsLon,
                    FeLat,
                    FeLon);
                Sb.AppendLine();
            }

            return Sb.ToString();
        }

        /// <summary>
        /// Builds guidance csv.
        /// </summary>
        /// <param name="Points">The points used by the operation.</param>
        /// <returns>The resulting guidance csv.</returns>

        private static String BuildGuidanceCsv
            (
            IReadOnlyList<GuidancePoint> Points
            )
        {
            // Minimal guidance export covers the core turn-by-turn fields consumed by operator tools.
            StringBuilder Sb = new StringBuilder();
            Sb.AppendLine("seq,pass_no,action,x,y,lat,lon,depth_mm,heading_deg,blade,instruction");
            for (Int32 Iter = 0; Iter < Points.Count; Iter += 1)
            {
                dynamic P = Points[Iter];
                Sb.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F3},{4:F3},{5:F7},{6:F7},{7:F1},{8:F1},{9},{10}", (Int32)P.Seq, (Int32)P.PassNo, (String)P.Action, (Double)P.X, (Double)P.Y, (Double)P.Lat, (Double)P.Lon, (Double)P.DepthMm, (Double)P.HeadingDeg, (String)P.Blade, (String)P.Instruction);
                Sb.AppendLine();
            }

            return Sb.ToString();
        }

        /// <summary>
        /// Builds pivot csv.
        /// </summary>
        /// <param name="Data">The data used by the operation.</param>
        /// <returns>The resulting pivot csv.</returns>

        private static String BuildPivotCsv
            (
            Pivot.PivotCsvData Data
            )
        {
            // Pivot schedule is serialized from typed rows so callers can consume either table or object model.
            StringBuilder Sb = new StringBuilder();
            foreach (KeyValuePair<String, String> Pair in Data.Metadata)
            {
                Sb.Append('#');
                Sb.Append(Pair.Key);
                Sb.Append('=');
                Sb.AppendLine(Pair.Value);
            }

            Sb.AppendLine("position,first_pass,last_pass,pass_count,bearing_deg,cardinal,move_deg,tip_lat,tip_lon,conflict_count");
            for (Int32 Iter = 0; Iter < Data.Rows.Count; Iter += 1)
            {
                Pivot.PivotCsvRow Row = Data.Rows[Iter];
                Sb.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F2},{5},{6:F2},{7:F7},{8:F7},{9}", Row.Position, Row.FirstPass, Row.LastPass, Row.PassCount, Row.BearingDeg, Row.Cardinal, Row.MoveDeg, Row.TipLat, Row.TipLon, Row.ConflictCount);
                Sb.AppendLine();
            }

            return Sb.ToString();
        }

        /// <summary>
        /// Fits roads and pads above the field design and reserves their cut.
        /// The grid target becomes the early surface: field design, plus reserved
        /// depth where that cut is held back.
        /// </summary>
        /// <param name="Result">Run that receives the surface and warnings.</param>
        /// <param name="Grid">Field grid. Its target is replaced.</param>
        /// <param name="Field">Field whose boundary clips the works.</param>
        /// <param name="Opt">Road and pad options.</param>
        /// <returns>The surface, or null when the run has no roads or pads.</returns>
        private static RoadPadSurface? BeginRoads
            (
            HaulBuilderResult Result,
            Grid Grid,
            AgdField Field,
            HaulBuilderOptions Opt
            )
        {
            if ((Opt.Roads.Count == 0) && (Opt.WellPads.Count == 0))
            {
                return null;
            }

            List<(Double X, Double Y)>? Boundary = null;
            if (Field.Boundary.Count >= 3)
            {
                Boundary = GridMath.OrderBoundaryRing(Field.Boundary);
            }

            RoadPadSurface Surface = RoadPadBuild.Prepare(Grid, Opt, Boundary);
            Result.RoadPads = Surface;
            foreach (String Warning in Surface.Warnings)
            {
                Result.Messages.Add(Warning.StartsWith("WARNING:", StringComparison.Ordinal)
                    ? Warning
                    : "WARNING: " + Warning);
            }

            if (!Surface.RoadTopOk)
            {
                throw new InvalidOperationException(
                    Surface.RoadTopFailure.Length > 0
                        ? Surface.RoadTopFailure
                        : "Road top does not sit on the final field design.");
            }

            return Surface;
        }

        /// <summary>
        /// Copies road and pad courses onto the guidance the caller already reads,
        /// and adds that stage to the guidance clock.
        /// Field guidance is built before these trips exist, so without this copy
        /// the published hours and the route list stay at the field-only plan.
        /// A run that skipped guidance has no guidance clock. Its route estimate
        /// already walks the appended passes, so this method only adds the points.
        /// </summary>
        /// <param name="Result">Run whose guidance points and guidance clock are extended.</param>
        /// <param name="Grid">Grid whose zone projects the new points to latitude and longitude.</param>
        /// <param name="Surface">Surface that holds the guided courses and the stage hours.</param>
        /// <param name="Opt">Field efficiency and guidance export flags.</param>
        /// <param name="RoadPasses">Road and pad trips in the same order as <see cref="RoadPadSurface.RoadCourses"/>.</param>
        internal static void PublishRoadGuidance
            (
            HaulBuilderResult Result,
            Grid Grid,
            RoadPadSurface Surface,
            HaulBuilderOptions Opt,
            IReadOnlyList<Pass> RoadPasses
            )
        {
            if ((Surface.RoadCourses.Count == 0)
                && (Surface.RoadStageHours <= 0.0)
                && (Surface.BladeShapingHours <= 0.0))
            {
                return;
            }

            Int32 FirstIndex = FirstRoadPassIndex(Result, RoadPasses);
            List<GuidancePoint> Added = BuildRoadGuidancePoints(
                Result,
                Grid,
                Surface,
                RoadPasses,
                FirstIndex);
            if (Added.Count > 0)
            {
                if (Result.Guidance != null)
                {
                    Result.Guidance.Points.AddRange(Added);
                    Int32 PassCount = Result.Guidance.NPasses;
                    for (Int32 Index = 0; Index < Added.Count; Index += 1)
                    {
                        if (Added[Index].PassNo > PassCount)
                        {
                            PassCount = Added[Index].PassNo;
                        }
                    }

                    Result.Guidance.NPasses = PassCount;
                }

                // BuildGuidance copied the field points into a second list. Keep both.
                if ((Result.Guidance == null)
                    || !ReferenceEquals(Result.Guidance.Points, Result.GuidancePoints))
                {
                    Result.GuidancePoints.AddRange(Added);
                }

                if (Opt.IncludeGuidanceCsv)
                {
                    Result.CsvTextByName["guidance"] = BuildGuidanceCsv(Result.GuidancePoints);
                }

                if (Opt.IncludeGuidancePng)
                {
                    Result.PngBytesByName["guidance"] = Render.RenderGuidancePng(
                        Grid,
                        Result.GuidancePoints,
                        HaulSettingConstants.PixelsPerCell,
                        Opt.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
                        Result.Route?.OrderedPasses);
                }
            }

            AddRoadStageToGuidanceClock(Result, Surface, Opt, FirstIndex);
        }

        /// <summary>
        /// Turns each road and pad course into the same waypoint records the field uses.
        /// </summary>
        /// <param name="Result">Run, read for the sequence and distance already published.</param>
        /// <param name="Grid">Grid whose zone projects each sample.</param>
        /// <param name="Surface">Surface that holds the courses.</param>
        /// <param name="RoadPasses">Trips aligned with the courses, used for the cut and fill depth.</param>
        /// <param name="FirstIndex">Zero-based index of the first road trip in the published route.</param>
        /// <returns>Waypoints to append. Empty when the courses have no samples.</returns>
        private static List<GuidancePoint> BuildRoadGuidancePoints
            (
            HaulBuilderResult Result,
            Grid Grid,
            RoadPadSurface Surface,
            IReadOnlyList<Pass> RoadPasses,
            Int32 FirstIndex
            )
        {
            List<GuidancePoint> Added = new List<GuidancePoint>();
            Int32 Sequence = Result.GuidancePoints.Count;
            Double CumulativeM = 0.0;
            if (Result.GuidancePoints.Count > 0)
            {
                CumulativeM = Result.GuidancePoints[Result.GuidancePoints.Count - 1].CumDistM;
            }

            if ((Result.Guidance != null) && (Result.Guidance.Points.Count > Sequence))
            {
                Sequence = Result.Guidance.Points.Count;
                CumulativeM = Result.Guidance.Points[Result.Guidance.Points.Count - 1].CumDistM;
            }

            for (Int32 TripIndex = 0; TripIndex < Surface.RoadCourses.Count; TripIndex += 1)
            {
                TripGuidance.TripCourse Course = Surface.RoadCourses[TripIndex];
                Pass? Trip = TripIndex < RoadPasses.Count ? RoadPasses[TripIndex] : null;
                Int32 PassNo = FirstIndex + TripIndex + 1;
                Double CutDepthMm = Trip == null ? 0.0 : MeanDepthMm(Trip.CutCells);
                Double FillDepthMm = Trip == null ? 0.0 : MeanDepthMm(Trip.FillCells);
                Boolean Started = false;
                Double PreviousX = 0.0;
                Double PreviousY = 0.0;
                foreach (TripGuidance.GuidancePoint Sample in Course.Points)
                {
                    Double SegmentM = 0.0;
                    if (Started)
                    {
                        Double Dx = Sample.X - PreviousX;
                        Double Dy = Sample.Y - PreviousY;
                        SegmentM = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                        CumulativeM += SegmentM;
                    }

                    Started = true;
                    PreviousX = Sample.X;
                    PreviousY = Sample.Y;
                    Sequence += 1;
                    String Action = RoadActionName(Sample.Action);
                    Double DepthMm = 0.0;
                    if (Sample.Action == TripGuidance.GuidanceAction.Cut)
                    {
                        DepthMm = CutDepthMm;
                    }
                    else if (Sample.Action == TripGuidance.GuidanceAction.Fill)
                    {
                        DepthMm = FillDepthMm;
                    }

                    (Double Lat, Double Lon) LatLon = Agd.LatLonFromUtm(
                        Sample.X,
                        Sample.Y,
                        Grid.Zone,
                        Grid.IsNorthern);
                    Added.Add(new GuidancePoint(
                        Sequence,
                        PassNo,
                        Action,
                        Sample.BladeDown ? "DOWN" : "UP",
                        Sample.X,
                        Sample.Y,
                        LatLon.Lat,
                        LatLon.Lon,
                        DepthMm,
                        BearingFromEastRad(Sample.HeadingRad),
                        SegmentM,
                        CumulativeM,
                        RoadGuidanceInstruction(Action, DepthMm)));
                }
            }

            return Added;
        }

        /// <summary>
        /// Adds the road and pad stage onto the guidance clock the published hours use.
        /// </summary>
        /// <param name="Result">Run whose <see cref="HaulBuilderResult.DetailedGuidanceTime"/> is replaced.</param>
        /// <param name="Surface">Stage hours and courses. The hours already include field efficiency.</param>
        /// <param name="Opt">Field efficiency, used to split productive time from the allowance.</param>
        /// <param name="FirstIndex">Zero-based index of the first road trip in the published route.</param>
        private static void AddRoadStageToGuidanceClock
            (
            HaulBuilderResult Result,
            RoadPadSurface Surface,
            HaulBuilderOptions Opt,
            Int32 FirstIndex
            )
        {
            GuidanceTiming.Result? Timing = Result.DetailedGuidanceTime;
            if ((Timing == null)
                || ((Surface.RoadStageHours <= 0.0) && (Surface.BladeShapingHours <= 0.0)))
            {
                return;
            }

            // The same split GuideRoadStage used when it stored RoadStageHours.
            Double Factor = ((Opt.FieldEfficiency > 0.0) && (Opt.FieldEfficiency <= 1.0))
                ? Opt.FieldEfficiency
                : 1.0;
            Double LoadedS = 0.0;
            Double UnloadedS = 0.0;
            Dictionary<LifecyclePlanner.Phase, Double> PhaseSeconds =
                new Dictionary<LifecyclePlanner.Phase, Double>(Timing.PhaseSeconds);
            Dictionary<Int32, Double> RouteSeconds =
                new Dictionary<Int32, Double>(Timing.RouteSeconds);
            for (Int32 TripIndex = 0; TripIndex < Surface.RoadCourses.Count; TripIndex += 1)
            {
                TripGuidance.TripCourse Course = Surface.RoadCourses[TripIndex];
                LoadedS += Course.CutSeconds + Course.LoadedSeconds + Course.SpreadSeconds + Course.GradeSeconds;
                UnloadedS += Course.TurnaroundSeconds + Course.EmptySeconds;
                AddPhaseSeconds(PhaseSeconds, LifecyclePlanner.Phase.Cut, Course.CutSeconds);
                AddPhaseSeconds(PhaseSeconds, LifecyclePlanner.Phase.Transit, Course.LoadedSeconds);
                AddPhaseSeconds(PhaseSeconds, LifecyclePlanner.Phase.Fill, Course.SpreadSeconds);
                AddPhaseSeconds(PhaseSeconds, LifecyclePlanner.Phase.TurnToGrade, Course.TurnaroundSeconds);
                AddPhaseSeconds(PhaseSeconds, LifecyclePlanner.Phase.Grade, Course.GradeSeconds);
                AddPhaseSeconds(PhaseSeconds, LifecyclePlanner.Phase.TransitToNextCut, Course.EmptySeconds);
                Int32 PassNo = FirstIndex + TripIndex + 1;
                Double Have = 0.0;
                RouteSeconds.TryGetValue(PassNo, out Have);
                RouteSeconds[PassNo] = Have + Course.ProductiveSeconds;
            }

            Double MotionS = LoadedS + UnloadedS;
            if (MotionS <= 0.0)
            {
                // Hours were stored without a course breakdown. Keep them on the clock anyway.
                MotionS = Surface.RoadStageHours * Factor * Constants.SECONDS_PER_HOUR;
            }

            Double ScheduledS = Surface.RoadStageHours * Constants.SECONDS_PER_HOUR;
            Double AllowanceS = ScheduledS - MotionS;
            if (AllowanceS < 0.0)
            {
                AllowanceS = 0.0;
            }

            Double BladeS = Surface.BladeShapingHours * Constants.SECONDS_PER_HOUR;
            List<GuidanceTiming.CurveViolation> Violations =
                new List<GuidanceTiming.CurveViolation>(Timing.CurveViolations);
            Result.DetailedGuidanceTime = new GuidanceTiming.Result(
                PhaseSeconds,
                Timing.PhaseDistanceM,
                RouteSeconds,
                Timing.RouteDistanceM,
                Timing.MotionSeconds + MotionS,
                Timing.ConstantSpeedSeconds + MotionS,
                Timing.EventSeconds + BladeS,
                Timing.FieldEfficiencyAllowanceSeconds + AllowanceS,
                Timing.DistanceM,
                Timing.LoadedSeconds + LoadedS,
                Timing.LoadedDistanceM,
                Timing.UnloadedSeconds + UnloadedS,
                Timing.UnloadedDistanceM,
                Timing.CurvatureLimitedDistanceM,
                Timing.MotionBlockCount,
                Timing.CurvatureConstraintCount,
                Timing.ForcedStopCount,
                Timing.MinimumObservedCurveRadiusM,
                Violations);
        }

        /// <summary>
        /// Adds seconds to one lifecycle phase, creating the entry when the field plan had none.
        /// </summary>
        /// <param name="PhaseSeconds">Phase clock being extended.</param>
        /// <param name="Phase">Phase that owns the seconds.</param>
        /// <param name="Seconds">Productive seconds to add. Zero is left unchanged.</param>
        private static void AddPhaseSeconds
            (
            Dictionary<LifecyclePlanner.Phase, Double> PhaseSeconds,
            LifecyclePlanner.Phase Phase,
            Double Seconds
            )
        {
            if (Seconds == 0.0)
            {
                return;
            }

            Double Have = 0.0;
            PhaseSeconds.TryGetValue(Phase, out Have);
            PhaseSeconds[Phase] = Have + Seconds;
        }

        /// <summary>
        /// Zero-based index of the first road trip in the published route.
        /// When the trips are not on that route, they are numbered after the last guided haul.
        /// </summary>
        /// <param name="Result">Run whose route and guidance points are already published.</param>
        /// <param name="RoadPasses">Road and pad trips appended to that route.</param>
        /// <returns>Zero-based index. The first road pass number is this value plus one.</returns>
        private static Int32 FirstRoadPassIndex
            (
            HaulBuilderResult Result,
            IReadOnlyList<Pass> RoadPasses
            )
        {
            Int32 NextPass = 1;
            for (Int32 Index = 0; Index < Result.GuidancePoints.Count; Index += 1)
            {
                Int32 After = Result.GuidancePoints[Index].PassNo + 1;
                if (After > NextPass)
                {
                    NextPass = After;
                }
            }

            if (Result.Guidance != null)
            {
                for (Int32 Index = 0; Index < Result.Guidance.Points.Count; Index += 1)
                {
                    Int32 After = Result.Guidance.Points[Index].PassNo + 1;
                    if (After > NextPass)
                    {
                        NextPass = After;
                    }
                }
            }

            Int32 First = NextPass - 1;
            if ((Result.Route == null) || (RoadPasses.Count == 0))
            {
                return First;
            }

            for (Int32 Index = 0; Index < Result.Route.OrderedPasses.Count; Index += 1)
            {
                if (ReferenceEquals(Result.Route.OrderedPasses[Index], RoadPasses[0]))
                {
                    return Index;
                }
            }

            return First;
        }

        /// <summary>
        /// Maps a road-course action onto the action code field guidance already exports.
        /// </summary>
        /// <param name="Action">Action stored on the road course.</param>
        /// <returns>The exported action code.</returns>
        private static String RoadActionName
            (
            TripGuidance.GuidanceAction Action
            )
        {
            return Action switch
            {
                TripGuidance.GuidanceAction.Cut => "CUT",
                TripGuidance.GuidanceAction.Fill => "FILL",
                TripGuidance.GuidanceAction.Grade => "GRADE",
                TripGuidance.GuidanceAction.Carry => "HAUL",
                TripGuidance.GuidanceAction.Return => "RETURN",
                _ => "MOVE",
            };
        }

        /// <summary>
        /// Operator text for one exported road or pad action.
        /// </summary>
        /// <param name="Action">Exported action code.</param>
        /// <param name="DepthMm">Mean cut or fill depth in millimetres. Zero on a travel action.</param>
        /// <returns>The instruction stored on the waypoint.</returns>
        private static String RoadGuidanceInstruction
            (
            String Action,
            Double DepthMm
            )
        {
            return Action switch
            {
                "CUT" => String.Format(
                    CultureInfo.InvariantCulture,
                    "Road or pad: cut approximately {0:F0} mm",
                    DepthMm),
                "FILL" => String.Format(
                    CultureInfo.InvariantCulture,
                    "Road or pad: fill approximately {0:F0} mm",
                    DepthMm),
                "GRADE" => "Road or pad: grade the completed fill",
                "HAUL" => "Road or pad: travel loaded",
                "RETURN" => "Road or pad: travel unloaded",
                _ => "Road or pad: turn around",
            };
        }

        /// <summary>
        /// Bearing in degrees clockwise from north, from a heading in radians anticlockwise from east.
        /// </summary>
        /// <param name="HeadingRad">Heading on the road course.</param>
        /// <returns>Bearing in the range 0 to 360.</returns>
        private static Double BearingFromEastRad
            (
            Double HeadingRad
            )
        {
            Double Degrees = 90.0 - ((HeadingRad * Constants.DEGREES_PER_HALF_TURN) / Math.PI);
            Degrees %= 360.0;
            if (Degrees < 0.0)
            {
                Degrees += 360.0;
            }

            return Degrees;
        }

        /// <summary>
        /// Mean absolute depth of a cut or fill list, in millimetres.
        /// </summary>
        /// <param name="Cells">Cells and depths on one side of a trip. Empty returns zero.</param>
        /// <returns>Mean depth in millimetres.</returns>
        private static Double MeanDepthMm
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            if (Cells.Count == 0)
            {
                return 0.0;
            }

            Double Sum = 0.0;
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                Sum += Math.Abs(Cells[Index].DepthM);
            }

            return (Sum / Cells.Count) * Constants.MILLIMETERS_PER_METER;
        }

        /// <summary>
        /// Places the road stage on the ground flow left, then returns leftover reserve to correcting.
        /// The grid's existing ground is restored before the method returns.
        /// </summary>
        /// <param name="Grid">Existing ground. The flow passes are applied, then the survey is restored.</param>
        /// <param name="Surface">Pan, reserve, and the road-stage passes.</param>
        /// <param name="Opt">Bowl, depth limit, and speeds.</param>
        /// <param name="Passes">Flow, cluster, and thin-cut trips. Correcting has not run.</param>
        /// <param name="CutLeft">Cut still to assign. Receives unused reserve and loses pan cut the road took.</param>
        /// <param name="FillLeft">Fill still to assign. Pan cells are cleared.</param>
        /// <param name="Ledger">Required depths, updated to match the cut correcting may still take.</param>
        private static void PlaceRoadBeforeCorrecting
            (
            Grid Grid,
            RoadPadSurface Surface,
            HaulBuilderOptions Opt,
            List<Pass> Passes,
            Double[,] CutLeft,
            Double[,] FillLeft,
            HaulWorkLedger Ledger
            )
        {
            if (Surface.StagePasses != null)
            {
                // The search can enter correcting on more than one path. The road stage runs once.
                return;
            }

            Double[,] Survey = (Double[,])Grid.Existing.Clone();
            try
            {
                RoadPadBuild.AccountBeforeRoadStage(Grid, Surface, Passes);
                List<Pass> RoadPasses = RoadPadBuild.BuildPasses(Grid, Surface, Opt);
                RoadPadBuild.HandReserveToCorrecting(
                    Grid,
                    Surface,
                    RoadPasses,
                    CutLeft,
                    FillLeft,
                    Ledger);
                Surface.StagePasses = RoadPasses;
            }
            finally
            {
                RoadPadBuild.RestoreSurvey(Grid, Survey);
            }
        }

        /// <summary>
        /// Publishes the road stage, checks the finished ground, and writes the road report.
        /// The passes were built after flow and before correcting.
        /// </summary>
        /// <param name="Result">Run that receives the passes and the report.</param>
        /// <param name="Grid">Grid whose target becomes the final design.</param>
        /// <param name="Flow">Flow field used to redraw the map.</param>
        /// <param name="Surface">Prepared road and pad surface.</param>
        /// <param name="Opt">Speeds, bowl, and blade-shaping rates.</param>
        /// <param name="PlannedPasses">Pass list the timing report reads.</param>
        /// <param name="PlannedRoute">Route the timing report reads.</param>
        private static void FinishRoads
            (
            HaulBuilderResult Result,
            Grid Grid,
            FlowField Flow,
            RoadPadSurface Surface,
            HaulBuilderOptions Opt,
            PassResult PlannedPasses,
            Route PlannedRoute
            )
        {
            Double[,] Survey = (Double[,])Grid.Existing.Clone();
            List<Pass> RoadPasses;
            if (Surface.StagePasses != null)
            {
                // Flow already ran the road stage. These figures are the ground that stage saw.
                RoadPasses = Surface.StagePasses;
            }
            else
            {
                try
                {
                    RoadPadBuild.AccountBeforeRoadStage(Grid, Surface, PlannedPasses.Passes);
                    RoadPasses = RoadPadBuild.BuildPasses(Grid, Surface, Opt);
                    Surface.ReserveUsedBcy = Surface.FieldCutBcy;
                    Surface.UnusedReserveBcy = Math.Max(0.0, Surface.ReserveAvailableBcy - Surface.FieldCutBcy);
                    Surface.StagePasses = RoadPasses;
                }
                finally
                {
                    RoadPadBuild.RestoreSurvey(Grid, Survey);
                }
            }

            Result.Messages.Add(RoadPadBuild.FormatBalanceLine(Surface));
            Surface.FieldHoursPerBcy = RoadPadBuild.FieldHoursPerBcy(Grid, PlannedPasses.Passes, Opt);
            if (Opt.MinTripLoadPct > 0.0)
            {
                // A road cell past the road tolerance is kept inside Drop. The finish check still sees it.
                Double Swell = Opt.SwellFactor > 0.0 ? Opt.SwellFactor : 1.0;
                MinimumLoadGate.DropResult Dropped = MinimumLoadGate.Drop(
                    RoadPasses,
                    Opt.ScraperCapacityLcy / Swell,
                    Opt.MinTripLoadPct);
                if (Dropped.Count > 0)
                {
                    Result.UnpublishedHaulCount += Dropped.Count;
                    Result.UnpublishedLoadBcy += Dropped.LoadBcy;
                    Result.Messages.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "Minimum load {0:P0} left {1} road hauls unpublished ({2:F3} BCY). Their cells stay on the grid.",
                        Opt.MinTripLoadPct,
                        Dropped.Count,
                        Dropped.LoadBcy));
                }
            }

            InsertRoadPasses(Result, PlannedPasses, PlannedRoute, RoadPasses);
            if (!ReferenceEquals(Result.PassResult, PlannedPasses)
                || !ReferenceEquals(Result.Route, PlannedRoute))
            {
                // Guidance may have replaced the published route with a cleanup route.
                InsertRoadPasses(Result, Result.PassResult, Result.Route, RoadPasses);
            }

            ShiftGuidancePastRoads(Result, RoadPasses);
            List<Pass> Finished = (Result.PassResult != null)
                ? Result.PassResult.Passes
                : PlannedPasses.Passes;
            RoadPadBuild.RequireRoadBalance(Surface);
            // A cell that misses is a warning. The operator still gets the plan and finishes those cells by hand.
            Result.FieldTargetMiss = RoadPadBuild.MeasureFieldTarget(
                Survey,
                Grid,
                Surface,
                Finished,
                Opt.ToleranceMm,
                Opt.GradeToleranceMm);
            if (Result.FieldTargetMiss != null)
            {
                Result.Messages.Add(Result.FieldTargetMiss.FormatMessage());
            }

            Result.PanTargetMiss = RoadPadBuild.MeasurePanTarget(
                Survey,
                Grid,
                Surface,
                Finished,
                new List<Pass>(),
                Opt.ToleranceMm);
            if (Result.PanTargetMiss != null)
            {
                Result.Messages.Add("WARNING: " + Result.PanTargetMiss.FormatMessage());
            }

            Result.Messages.Add(RoadPadBuild.FormatReserveLine(Surface));

            // Field guidance and its clock were closed before these trips existed.
            PublishRoadGuidance(Result, Grid, Surface, Opt, RoadPasses);
            Int32 Handled = RoadPadBuild.CountCutBelowAndFilled(Grid, Surface, PlannedPasses.Passes);
            if ((Result.PassResult != null) && !ReferenceEquals(Result.PassResult, PlannedPasses))
            {
                Handled = Math.Max(
                    Handled,
                    RoadPadBuild.CountCutBelowAndFilled(Grid, Surface, Result.PassResult.Passes));
            }

            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Double-handled cells: {0}.",
                Handled));
            if (Handled > 0)
            {
                // Wasted work, not a wrong surface. The finish measures above score the surface.
                Result.Messages.Add(
                    "WARNING: A cell was cut below the surface it aims at and also filled. Double-handled cells: " + Handled.ToString(CultureInfo.InvariantCulture) + ".");
            }

            PublishRoadDesign(Result, Grid, Flow, Surface, Opt);
        }

        /// <summary>
        /// Copies the final design onto the grid and stores the road report.
        /// </summary>
        /// <param name="Result">Run that receives the map and the report.</param>
        /// <param name="Grid">Grid whose target is replaced.</param>
        /// <param name="Flow">Flow field used to redraw the map.</param>
        /// <param name="Surface">Prepared road and pad surface.</param>
        /// <param name="Opt">Map pixel settings.</param>
        private static void PublishRoadDesign
            (
            HaulBuilderResult Result,
            Grid Grid,
            FlowField Flow,
            RoadPadSurface Surface,
            HaulBuilderOptions Opt
            )
        {
            RoadPadBuild.PublishFinal(Grid, Surface);
            Result.PngBytesByName["main"] = Render.RenderPng(
                Grid,
                Flow,
                HaulSettingConstants.PixelsPerCell,
                HaulSettingConstants.FlowArrowStrideCells);
            Result.CsvTextByName["roads"] = Surface.FormatReport();
            Result.Messages.Add(String.Format(
                CultureInfo.InvariantCulture,
                "Roads and pads: fill {0:F1} BCY, field shift {1:F3} ft, road stage {2:F2} h, pan {3:F1} BCY, blade {4:F1} BCY, blade shaping {5:F2} h.",
                Surface.RoadFillBcy,
                Surface.FieldShiftFt,
                Surface.RoadStageHours,
                Surface.PanHaulBcy,
                Surface.BladeMoveBcy,
                Surface.BladeShapingHours));
            String Stage = Surface.FormatStage();
            if (Stage.Length > 0)
            {
                Result.Messages.Add(Stage);
            }
        }

        /// <summary>
        /// Inserts road passes after flow and before correcting.
        /// A pass already on the list is left where it is.
        /// </summary>
        /// <param name="Result">Run whose correcting index moves when trips are inserted ahead of it.</param>
        /// <param name="Passes">Pass list to extend. Null skips the call.</param>
        /// <param name="Route">Route to extend. Null extends only the pass list.</param>
        /// <param name="RoadPasses">Road-stage passes, in lane order.</param>
        private static void InsertRoadPasses
            (
            HaulBuilderResult Result,
            PassResult? Passes,
            Route? Route,
            List<Pass> RoadPasses
            )
        {
            if ((Passes == null) || (RoadPasses.Count == 0))
            {
                return;
            }

            Int32 InsertAt = IndexBeforeLaterPhase(Passes.Passes);
            Int32 Added = 0;
            foreach (Pass RoadPass in RoadPasses)
            {
                if (Passes.Passes.Contains(RoadPass))
                {
                    continue;
                }

                Passes.Passes.Insert(InsertAt + Added, RoadPass);
                Added += 1;
            }

            if ((Added > 0)
                && (Result.HaulOptimization != null)
                && ReferenceEquals(Passes.Passes, Result.HaulOptimization.PassResult.Passes)
                && (Result.HaulOptimization.CorrectingStartsAtRoute > InsertAt))
            {
                // The index is 1-based and was recorded before these trips existed.
                Result.HaulOptimization.CorrectingStartsAtRoute += Added;
            }

            if (Route == null)
            {
                return;
            }

            if (!ReferenceEquals(Route.OrderedPasses, Passes.Passes))
            {
                Int32 RouteAt = IndexBeforeLaterPhase(Route.OrderedPasses);
                Int32 RouteAdded = 0;
                foreach (Pass RoadPass in RoadPasses)
                {
                    if (Route.OrderedPasses.Contains(RoadPass))
                    {
                        continue;
                    }

                    Route.OrderedPasses.Insert(RouteAt + RouteAdded, RoadPass);
                    RouteAdded += 1;
                }
            }

            Route.Order.Clear();
            for (Int32 Index = 0; Index < Route.OrderedPasses.Count; Index += 1)
            {
                Route.Order.Add(Passes.Passes.IndexOf(Route.OrderedPasses[Index]));
            }
        }

        /// <summary>
        /// Moves the guidance number of every haul behind the inserted road trips.
        /// Guidance was numbered before those trips existed, so without this a haul is shown with another haul's path.
        /// </summary>
        /// <param name="Result">Run whose waypoints, lifecycle, clock, and warnings are renumbered.</param>
        /// <param name="RoadPasses">Road trips, already inserted into the published route as one block.</param>
        internal static void ShiftGuidancePastRoads
            (
            HaulBuilderResult Result,
            IReadOnlyList<Pass> RoadPasses
            )
        {
            if ((Result.Route == null) || (RoadPasses.Count == 0))
            {
                return;
            }

            Int32 InsertedAt = Result.Route.OrderedPasses.IndexOf(RoadPasses[0]);
            if (InsertedAt < 0)
            {
                return;
            }

            Int32 Added = RoadPasses.Count;
            Int32 Moved(Int32 Number)
            {
                return Number > InsertedAt ? Number + Added : Number;
            }

            MoveWaypoints(Result.GuidancePoints, Moved);
            if ((Result.Guidance != null) && !ReferenceEquals(Result.Guidance.Points, Result.GuidancePoints))
            {
                MoveWaypoints(Result.Guidance.Points, Moved);
            }

            if (Result.LifecycleGuidance != null)
            {
                // The refused-leaving copy can share segments with the published list. Each moves once.
                HashSet<LifecyclePlanner.Segment> Segments =
                    new HashSet<LifecyclePlanner.Segment>(Result.LifecycleGuidance.Segments);
                if (Result.LifecycleGuidance.LeavingForbiddenSegments != null)
                {
                    Segments.UnionWith(Result.LifecycleGuidance.LeavingForbiddenSegments);
                }

                foreach (LifecyclePlanner.Segment Segment in Segments)
                {
                    Segment.RouteNumber = Moved(Segment.RouteNumber);
                }
            }

            if (Result.DetailedGuidanceTime != null)
            {
                MoveKeys(Result.DetailedGuidanceTime.RouteSeconds, Moved);
                MoveKeys(Result.DetailedGuidanceTime.RouteDistanceM, Moved);
            }

            for (Int32 Index = 0; Index < Result.DrivabilityIssues.Count; Index += 1)
            {
                DrivabilityIssue Issue = Result.DrivabilityIssues[Index];
                Result.DrivabilityIssues[Index] = new DrivabilityIssue(Moved(Issue.RouteNumber), Issue.Warning);
            }
        }

        /// <summary>
        /// Rewrites the haul number on each waypoint. Everything else on the waypoint is kept.
        /// </summary>
        /// <param name="Points">Waypoints, updated in place.</param>
        /// <param name="Moved">New number for an old one.</param>
        private static void MoveWaypoints
            (
            List<GuidancePoint> Points,
            Func<Int32, Int32> Moved
            )
        {
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                GuidancePoint Point = Points[Index];
                Int32 Number = Moved(Point.PassNo);
                if (Number == Point.PassNo)
                {
                    continue;
                }

                Points[Index] = new GuidancePoint(
                    Point.Seq,
                    Number,
                    Point.Action,
                    Point.Blade,
                    Point.X,
                    Point.Y,
                    Point.Lat,
                    Point.Lon,
                    Point.DepthMm,
                    Point.HeadingDeg,
                    Point.SegDistM,
                    Point.CumDistM,
                    Point.Instruction);
            }
        }

        /// <summary>
        /// Rewrites the haul number each value is stored under.
        /// </summary>
        /// <param name="Values">Values by haul number, updated in place.</param>
        /// <param name="Moved">New number for an old one.</param>
        private static void MoveKeys
            (
            Dictionary<Int32, Double> Values,
            Func<Int32, Int32> Moved
            )
        {
            List<KeyValuePair<Int32, Double>> Old = new List<KeyValuePair<Int32, Double>>(Values);
            Values.Clear();
            foreach (KeyValuePair<Int32, Double> Entry in Old)
            {
                Values[Moved(Entry.Key)] = Entry.Value;
            }
        }

        /// <summary>
        /// Index of the first correcting or finishing trip. The road stage belongs in front of it.
        /// </summary>
        /// <param name="Passes">Trips in planner order.</param>
        /// <returns>The index. The count when every trip is still a flow phase.</returns>
        private static Int32 IndexBeforeLaterPhase
            (
            IReadOnlyList<Pass> Passes
            )
        {
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Current = Passes[Index];
                if ((Current.Stage == HaulStage.Correcting) || Current.Finishing)
                {
                    return Index;
                }
            }

            return Passes.Count;
        }

        /// <summary>
        /// Millimetre places kept on entry. Finer than a whole millimetre, and
        /// coarser than the error from five-decimal-inch display and back.
        /// </summary>
        private const Int32 ENTRY_DEPTH_DECIMALS = 3;

        /// <summary>
        /// Rounds the millimetre depths the search reads so an imperial display
        /// round trip plans the same field as the whole millimetre it came from.
        /// </summary>
        /// <param name="Opt">Cloned options the run will read. The caller's object is not changed.</param>
        /// <exception cref="ArgumentOutOfRangeException">The rounded maximum depth is not positive.</exception>
        private static void CanonicalizeEntryDepths
            (
            HaulBuilderOptions Opt
            )
        {
            Opt.MaxDepthMm = CanonicalMillimetres(Opt.MaxDepthMm);
            Opt.ToleranceMm = CanonicalMillimetres(Opt.ToleranceMm);
            Opt.GradeToleranceMm = CanonicalMillimetres(Opt.GradeToleranceMm);
            // A value that only looked positive because of leftover fractions is not a depth.
            if (!Double.IsFinite(Opt.MaxDepthMm) || (Opt.MaxDepthMm <= 0.0))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(Opt.MaxDepthMm),
                    "Value must be finite and greater than zero.");
            }
        }

        /// <summary>
        /// Rounds one millimetre setting to the entry precision.
        /// </summary>
        /// <param name="Value">Depth in millimetres, as the caller passed it.</param>
        /// <returns>The same number when it is not finite. Otherwise the rounded depth.</returns>
        static internal Double CanonicalMillimetres
            (
            Double Value
            )
        {
            if (!Double.IsFinite(Value))
            {
                return Value;
            }

            // Away from zero matches the display rounding Designer uses on the way into inches.
            return Math.Round(Value, ENTRY_DEPTH_DECIMALS, MidpointRounding.AwayFromZero);
        }

        /// <summary>
        /// Executes the clone options operation.
        /// </summary>
        /// <param name="Options">Configuration controlling the operation.</param>
        /// <returns>The resulting clone options.</returns>

        static internal HaulBuilderOptions CloneOptions
            (
            HaulBuilderOptions Options
            )
        {
            // Cloning ensures the result captures immutable run configuration.
            HaulBuilderOptions Copy = new HaulBuilderOptions
            {
                AgdPath = Options.AgdPath,
                GridSizeFt = Options.GridSizeFt,
                ToleranceMm = Options.ToleranceMm,
                GradeToleranceMm = Options.GradeToleranceMm,
                MinTripLoadPct = Options.MinTripLoadPct,
                ResidueSweep = Options.ResidueSweep,
                MaxBladeUpTransitM = Options.MaxBladeUpTransitM,
                AllowLeaveField = Options.AllowLeaveField,
                EntryLineupFt = Options.EntryLineupFt,
                ExitStraightFt = Options.ExitStraightFt,
                ScraperCapacityLcy = Options.ScraperCapacityLcy,
                SwellFactor = Options.SwellFactor,
                CutFillRatio = Options.CutFillRatio,
                MaxDepthMm = Options.MaxDepthMm,
                BladeWidthMm = Options.BladeWidthMm,
                FieldEfficiency = Options.FieldEfficiency,
                CutSpeedMph = Options.CutSpeedMph,
                LoadedTravelSpeedMph = Options.LoadedTravelSpeedMph,
                FillSpeedMph = Options.FillSpeedMph,
                UnloadedTravelSpeedMph = Options.UnloadedTravelSpeedMph,
                AccelerationTimeS = Options.AccelerationTimeS,
                DecelerationTimeS = Options.DecelerationTimeS,
                IncludeCutFillPairCsv = Options.IncludeCutFillPairCsv,
                IncludeCutFillPairPng = Options.IncludeCutFillPairPng,
                IncludeGuidancePng = Options.IncludeGuidancePng,
                IncludeGuidanceCsv = Options.IncludeGuidanceCsv,
                TurnSpeedMph = Options.TurnSpeedMph,
                GradeSpeedMph = Options.GradeSpeedMph,
                MinimumTurningDiameterFt = Options.MinimumTurningDiameterFt,
                EquipmentLengthFt = Options.EquipmentLengthFt,
                MinimumWorkLengthFt = Options.MinimumWorkLengthFt,
                IncludeAnimationGif = Options.IncludeAnimationGif,
                IncludeAnimationFrames = Options.IncludeAnimationFrames,
                AnimationMode = Options.AnimationMode,
                EnablePivot = Options.EnablePivot,
                PivotCenter = Options.PivotCenter,
                PivotWheelbaseFt = Options.PivotWheelbaseFt,
                PivotClearanceFt = Options.PivotClearanceFt,
                PivotMoveCost = Options.PivotMoveCost,
                PivotMode = Options.PivotMode,
                PivotPixelsPerCell = Options.PivotPixelsPerCell,
                IncludePivotAnimationGif = Options.IncludePivotAnimationGif,
                IncludePivotAnimationFrames = Options.IncludePivotAnimationFrames,
                PivotAnimationStride = Options.PivotAnimationStride,
                EquipmentWidthFt = Options.EquipmentWidthFt,
                SkipHaulPlan = Options.SkipHaulPlan,
                SkipGuidance = Options.SkipGuidance,
                RandomRouteImageCount = Options.RandomRouteImageCount,
                RouteGuidanceImageCount = Options.RouteGuidanceImageCount,
                RandomRouteTripletCount = Options.RandomRouteTripletCount,
                EnableDebugTrace = Options.EnableDebugTrace,
                DebugTracePath = Options.DebugTracePath,
                PredictedSurfaceAgdPath = Options.PredictedSurfaceAgdPath,
                PlanProfile = Options.PlanProfile,
                RoadNrcsMinRoadbedFt = Options.RoadNrcsMinRoadbedFt,
                RoadMinLanes = Options.RoadMinLanes,
                RoadHeightFt = Options.RoadHeightFt,
                RoadSideSlope = Options.RoadSideSlope,
                RoadCrossSlopePct = Options.RoadCrossSlopePct,
                RoadMaxGradePct = Options.RoadMaxGradePct,
                PadDesignTurnRadiusFt = Options.PadDesignTurnRadiusFt,
                PadClearanceFt = Options.PadClearanceFt,
                PadExclusionRadiusFt = Options.PadExclusionRadiusFt,
                PadSlopeAwayPct = Options.PadSlopeAwayPct,
                PadSideSlope = Options.PadSideSlope,
                BladeShapingHoursPerFt = Options.BladeShapingHoursPerFt,
                BladeShapingHoursPerPad = Options.BladeShapingHoursPerPad,
                RoadMinTripLoadPct = Options.RoadMinTripLoadPct,
                RoadBladeMoveMaxFt = Options.RoadBladeMoveMaxFt,
                ReserveMaxDepthFt = Options.ReserveMaxDepthFt,
            };
            CopyOptimization(Options.Optimization, Copy.Optimization);
            Copy.CopyAllowLeaveSelectionFrom(Options);
            CopyPonding(Options.Ponding, Copy.Ponding);
            CopyDiesel(Options.Diesel, Copy.Diesel);
            Copy.ExcludePolygonSpecs.AddRange(Options.ExcludePolygonSpecs);
            foreach (RoadCentreline Road in Options.Roads)
            {
                Copy.Roads.Add(Road.Clone());
            }

            foreach (WellPad Pad in Options.WellPads)
            {
                Copy.WellPads.Add(Pad.Clone());
            }

            // The initializer assigns the profile options, which marks them explicit.
            // The caller's marks are what the preset must see.
            Copy.CopyExplicitProfileOptionsFrom(Options);
            Copy.ProfileSources = Options.ProfileSources;
            return Copy;
        }

        /// <summary>
        /// Copies tractor and diesel-price inputs onto the clone.
        /// </summary>
        /// <param name="Source">Inputs on the caller's options.</param>
        /// <param name="Destination">Inputs on the cloned options.</param>
        private static void CopyDiesel
            (
            DieselOptions Source,
            DieselOptions Destination
            )
        {
            if (Source == null)
            {
                throw new ArgumentNullException(nameof(Source));
            }

            Destination.MaxFuelGalPerHour = Source.MaxFuelGalPerHour;
            Destination.MaxDrawbarHp = Source.MaxDrawbarHp;
            Destination.PricePerGallon = Source.PricePerGallon;
            Destination.EmptyRigWeightLb = Source.EmptyRigWeightLb;
            Destination.LoadFactorLoad = Source.LoadFactorLoad;
            Destination.LoadFactorHaul = Source.LoadFactorHaul;
            Destination.LoadFactorDump = Source.LoadFactorDump;
            Destination.LoadFactorGrade = Source.LoadFactorGrade;
            Destination.LoadFactorReturn = Source.LoadFactorReturn;
            Destination.SoilCondition = Source.SoilCondition;
            Destination.RollingResistance = Source.RollingResistance;
            Destination.SoilDensityLbPerBcy = Source.SoilDensityLbPerBcy;
            Destination.ReducedThrottleLoad = Source.ReducedThrottleLoad;
            Destination.ReducedThrottleHaul = Source.ReducedThrottleHaul;
            Destination.ReducedThrottleDump = Source.ReducedThrottleDump;
            Destination.ReducedThrottleGrade = Source.ReducedThrottleGrade;
            Destination.ReducedThrottleReturn = Source.ReducedThrottleReturn;
            Destination.IdleHours = Source.IdleHours;
        }

        private static void CopyPonding(
            PondingOptions Source,
            PondingOptions Destination)
        {
            Destination.Optimize = Source.Optimize;
            Destination.ObjectiveMode = Source.ObjectiveMode;
            Destination.Audit = Source.Audit;
            Destination.NoImplicitAudit = Source.NoImplicitAudit;
            Destination.TargetSpillOutlets = Source.TargetSpillOutlets;
            Destination.SpillToleranceFt = Source.SpillToleranceFt;
            Destination.Weight = Source.Weight;
            Destination.CheckpointInterval = Source.CheckpointInterval;
            Destination.WarnDepthFt = Source.WarnDepthFt;
            Destination.WarnVolumeBcy = Source.WarnVolumeBcy;
            Destination.DesignRainfallIn = Source.DesignRainfallIn;
            Destination.FailOnWarn = Source.FailOnWarn;
            Destination.IncludeMap = Source.IncludeMap;
            Destination.MapPixelsPerCell = Source.MapPixelsPerCell;
            Destination.OutletSpecs.AddRange(Source.OutletSpecs);
            Destination.OutletPolygonSpecs.AddRange(Source.OutletPolygonSpecs);
        }

        /// <summary>
        /// Sequences one-strip interior loads, then other interior loads, then
        /// the field-edge batch. The reorder window stays inside each band.
        /// </summary>
        /// <param name="Passes">Loads to order.</param>
        /// <param name="EdgeCutCells">Cut cells owned by the field-edge batch.</param>
        /// <param name="EdgeFillCells">Fill cells owned by the field-edge batch.</param>
        /// <param name="Opt">Production options, including the reorder window.</param>
        /// <param name="Obstacles">Obstacle field.</param>
        /// <returns>The banded route and the size of each band.</returns>
        private static HaulRouteBanding.Result BandProductionRoute
            (
            IReadOnlyList<Pass> Passes,
            HashSet<(Int32 Bx, Int32 By)> EdgeCutCells,
            HashSet<(Int32 Bx, Int32 By)> EdgeFillCells,
            HaulBuilderOptions Opt,
            ObstacleField Obstacles
            )
        {
            return HaulRouteBanding.Apply(
                Passes,
                EdgeCutCells,
                EdgeFillCells,
                TwoOptCap: 1500,
                GradeReturn: true,
                DirectionAware: true,
                UnloadedTravelSpeedMph: Opt.UnloadedTravelSpeedMph,
                TurnSpeedMph: Opt.TurnSpeedMph,
                TurningCircleFt: Opt.MinimumTurningDiameterFt,
                Obstacles: Obstacles,
                StartCandidateCount: 8,
                ReorderWindow: Opt.Optimization.RouteReorderWindow,
                ReorderMaxRounds: 12,
                OrderByDistance: Opt.Optimization.OptimizeRouteOrderByDistance);
        }

        /// <summary>
        /// Executes the copy optimization operation.
        /// </summary>
        /// <param name="Source">The source used by the operation.</param>
        /// <param name="Destination">The destination used by the operation.</param>

        private static void CopyOptimization(
            HaulOptimizationOptions Source,
            HaulOptimizationOptions Destination)
        {
            Destination.RouteReorderWindow = Source.RouteReorderWindow;
            Destination.EnableEarlyFullStripBanding = Source.EnableEarlyFullStripBanding;
            Destination.OptimizeRouteOrderByDistance = Source.OptimizeRouteOrderByDistance;
            Destination.ClusterModeLoadFraction = Source.ClusterModeLoadFraction;
            Destination.PackingMinLoadPct = Source.PackingMinLoadPct;
            Destination.MultiPassReachFt = Source.MultiPassReachFt;
            Destination.BulkMaxDepthPerPassFt = Source.BulkMaxDepthPerPassFt;
            Destination.MaxFragmentsPerTrip = Source.MaxFragmentsPerTrip;
            Destination.MaxCleanupSweeps = Source.MaxCleanupSweeps;
            Destination.ScaleCostBaseline = Source.ScaleCostBaseline;
            Destination.LateCostRatio = Source.LateCostRatio;
            Destination.StopHaulingBcyPerAcre = Source.StopHaulingBcyPerAcre;
            Destination.DeepSpotMm = Source.DeepSpotMm;
            Destination.FinishDragPass = Source.FinishDragPass;
            Destination.MaxLoadedDetourRatio = Source.MaxLoadedDetourRatio;
        }

        /// <summary>
        /// Executes the validate options operation.
        /// </summary>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void ValidateOptions
            (
            HaulBuilderOptions Options
            )
        {
            // Rejects non-finite and non-positive option values.
            // A requested trace is checked here so a bad path fails before planning starts.
            DebugTrace.RequirePath(Options);

            static void Positive(Double Value, String Name)
            {
                if (!Double.IsFinite(Value) || (Value <= 0.0))
                    throw new ArgumentOutOfRangeException(
                        Name, "Value must be finite and greater than zero.");
            }

            Positive(Options.GridSizeFt, nameof(Options.GridSizeFt));
            if (!Double.IsFinite(Options.ToleranceMm)
                || (Options.ToleranceMm < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Options.ToleranceMm));
            if (!Double.IsFinite(Options.GradeToleranceMm)
                || (Options.GradeToleranceMm < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Options.GradeToleranceMm));
            if (!Double.IsFinite(Options.MinTripLoadPct)
                || (Options.MinTripLoadPct < 0.0)
                || (Options.MinTripLoadPct > 1.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Options.MinTripLoadPct));
            if (!Double.IsFinite(Options.MaxBladeUpTransitM)
                || (Options.MaxBladeUpTransitM < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Options.MaxBladeUpTransitM));
            LineupLengths.Validate(Options);
            if (!Enum.IsDefined(Options.PlanProfile))
                throw new ArgumentOutOfRangeException(
                    nameof(Options.PlanProfile));
            Positive(Options.ScraperCapacityLcy,
                nameof(Options.ScraperCapacityLcy));
            Positive(Options.SwellFactor, nameof(Options.SwellFactor));
            Positive(Options.CutFillRatio, nameof(Options.CutFillRatio));
            Positive(Options.MaxDepthMm, nameof(Options.MaxDepthMm));
            Positive(Options.BladeWidthMm, nameof(Options.BladeWidthMm));
            if (!Double.IsFinite(Options.FieldEfficiency)
                || (Options.FieldEfficiency <= 0.0)
                || (Options.FieldEfficiency > 1.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Options.FieldEfficiency));
            Positive(Options.CutSpeedMph, nameof(Options.CutSpeedMph));
            Positive(Options.LoadedTravelSpeedMph,
                nameof(Options.LoadedTravelSpeedMph));
            Positive(Options.FillSpeedMph, nameof(Options.FillSpeedMph));
            Positive(Options.UnloadedTravelSpeedMph,
                nameof(Options.UnloadedTravelSpeedMph));
            Positive(Options.TurnSpeedMph, nameof(Options.TurnSpeedMph));
            Positive(Options.GradeSpeedMph, nameof(Options.GradeSpeedMph));
            Positive(Options.AccelerationTimeS,
                nameof(Options.AccelerationTimeS));
            Positive(Options.DecelerationTimeS,
                nameof(Options.DecelerationTimeS));
            Positive(Options.MinimumTurningDiameterFt,
                nameof(Options.MinimumTurningDiameterFt));
            Positive(Options.EquipmentLengthFt,
                nameof(Options.EquipmentLengthFt));
            if (Options.MinimumWorkLengthFt.HasValue
                && (!Double.IsFinite(Options.MinimumWorkLengthFt.Value)
                    || (Options.MinimumWorkLengthFt.Value < 0.0)))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(Options.MinimumWorkLengthFt));
            }
            Positive(Options.EquipmentWidthFt,
                nameof(Options.EquipmentWidthFt));
            if (Options.RandomRouteImageCount < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.RandomRouteImageCount));
            if (Options.RouteGuidanceImageCount < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.RouteGuidanceImageCount));
            if (Options.RandomRouteTripletCount < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.RandomRouteTripletCount));
            if (!String.Equals(Options.AnimationMode, "cutfill",
                    StringComparison.OrdinalIgnoreCase)
                && !String.Equals(Options.AnimationMode, "topology",
                    StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException(
                    "AnimationMode must be 'cutfill' or 'topology'.",
                    nameof(Options.AnimationMode));
            if (Options.EnablePivot)
            {
                Positive(Options.PivotWheelbaseFt,
                    nameof(Options.PivotWheelbaseFt));
                if (!Double.IsFinite(Options.PivotClearanceFt)
                    || (Options.PivotClearanceFt < 0.0))
                    throw new ArgumentOutOfRangeException(
                        nameof(Options.PivotClearanceFt));
                if (!Double.IsFinite(Options.PivotMoveCost)
                    || (Options.PivotMoveCost < 0.0))
                    throw new ArgumentOutOfRangeException(
                        nameof(Options.PivotMoveCost));
                if (Options.PivotPixelsPerCell <= 0)
                    throw new ArgumentOutOfRangeException(
                        nameof(Options.PivotPixelsPerCell));
                if (Options.PivotAnimationStride <= 0)
                    throw new ArgumentOutOfRangeException(
                        nameof(Options.PivotAnimationStride));
                if (!String.Equals(Options.PivotMode, "cutfill",
                        StringComparison.OrdinalIgnoreCase)
                    && !String.Equals(Options.PivotMode, "topology",
                        StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException(
                        "PivotMode must be 'cutfill' or 'topology'.",
                        nameof(Options.PivotMode));
            }

            ValidateOptimizationOptions(Options);
            ValidatePondingOptions(Options.Ponding);
            DieselCost.Validate(Options.Diesel);
            RoadPadBuild.Validate(Options);
        }

        /// <summary>Rejects a ponding setting that is not a finite limit.</summary>
        /// <param name="Options">Ponding settings to check.</param>
        private static void ValidatePondingOptions(PondingOptions Options)
        {
            if (!Double.IsFinite(Options.SpillToleranceFt)
                || Options.SpillToleranceFt < 0.0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.SpillToleranceFt));
            if (!Double.IsFinite(Options.Weight) || Options.Weight < 0.0)
                throw new ArgumentOutOfRangeException(nameof(Options.Weight));
            if (Options.CheckpointInterval < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.CheckpointInterval));
            if (!Double.IsFinite(Options.WarnDepthFt)
                || Options.WarnDepthFt < 0.0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.WarnDepthFt));
            if (!Double.IsFinite(Options.WarnVolumeBcy)
                || Options.WarnVolumeBcy < 0.0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.WarnVolumeBcy));
            if (!Double.IsFinite(Options.DesignRainfallIn)
                || Options.DesignRainfallIn < 0.0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.DesignRainfallIn));
            if (Options.MapPixelsPerCell <= 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Options.MapPixelsPerCell));
        }

        /// <summary>
        /// Executes the validate optimization options operation.
        /// </summary>
        /// <param name="Options">Configuration controlling the operation.</param>

        private static void ValidateOptimizationOptions
            (
            HaulBuilderOptions Options
            )
        {
            HaulOptimizationOptions Optimization = Options.Optimization;
            if (Optimization.RouteReorderWindow < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.RouteReorderWindow));
            // Zero keeps hauling on the ribbon. Above one bowl is not a share of capacity.
            if (!Double.IsFinite(Optimization.ClusterModeLoadFraction)
                || (Optimization.ClusterModeLoadFraction < 0.0)
                || (Optimization.ClusterModeLoadFraction > 1.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.ClusterModeLoadFraction));
            if (!Double.IsFinite(Optimization.PackingMinLoadPct)
                || (Optimization.PackingMinLoadPct < 0.0)
                || (Optimization.PackingMinLoadPct > 1.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.PackingMinLoadPct));
            if (!Double.IsFinite(Optimization.MultiPassReachFt)
                || (Optimization.MultiPassReachFt < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.MultiPassReachFt));
            if (!Double.IsFinite(Optimization.BulkMaxDepthPerPassFt)
                || (Optimization.BulkMaxDepthPerPassFt < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.BulkMaxDepthPerPassFt));
            if (Optimization.MaxFragmentsPerTrip < 1)
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.MaxFragmentsPerTrip));
            if (Optimization.MaxCleanupSweeps < 0)
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.MaxCleanupSweeps));
            // Under one, a haul at the median price would be too dear, or every detour too long.
            if (!Double.IsFinite(Optimization.LateCostRatio)
                || (Optimization.LateCostRatio < 0.0)
                || ((Optimization.LateCostRatio > 0.0) && (Optimization.LateCostRatio < 1.0)))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.LateCostRatio));
            if (!Double.IsFinite(Optimization.StopHaulingBcyPerAcre)
                || (Optimization.StopHaulingBcyPerAcre < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.StopHaulingBcyPerAcre));
            if (!Double.IsFinite(Optimization.DeepSpotMm)
                || (Optimization.DeepSpotMm < 0.0))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.DeepSpotMm));
            if (!Double.IsFinite(Optimization.MaxLoadedDetourRatio)
                || (Optimization.MaxLoadedDetourRatio < 0.0)
                || ((Optimization.MaxLoadedDetourRatio > 0.0) && (Optimization.MaxLoadedDetourRatio < 1.0)))
                throw new ArgumentOutOfRangeException(
                    nameof(Optimization.MaxLoadedDetourRatio));
        }

        /// <summary>Retains stable reasons for work deferred before compact preflight.</summary>
        private static IReadOnlyList<HaulDeferredWork>
            PreserveExistingDeferredReasons
            (
            IReadOnlyList<HaulDeferredWork> Current,
            IReadOnlyList<HaulDeferredWork> Existing
            )
        {
            Dictionary<(
                HaulLaneBuilder.WorkKind Kind,
                (Int32 Bx, Int32 By) Cell,
                Int32 LayerIndex), String> Reasons = Existing.ToDictionary(
                    Entry => (Entry.Kind, Entry.Cell, Entry.LayerIndex),
                    Entry => Entry.Reason);
            return Current.Select(Entry => Reasons.TryGetValue(
                    (Entry.Kind, Entry.Cell, Entry.LayerIndex),
                    out String? Reason)
                ? new HaulDeferredWork(
                    Entry.Kind,
                    Entry.Cell,
                    Entry.LayerIndex,
                    Entry.DepthM,
                    Entry.VolumeBcy,
                    Reason)
                : Entry).ToList();
        }
    }
}

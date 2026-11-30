using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace HaulBuilder;

/// <summary>
/// Production end-to-end in-memory haul-planning pipeline.
/// </summary>
public sealed class HaulBuilderEngine
{
	/// <summary>Ensures guidance progress percentages never move backward.</summary>
	private sealed class MonotonicGuidanceProgress
	{
		private readonly IProgress<GuidanceBuildProgress> Target;

		private readonly object Gate = new object();

		private double LastPercent;

		/// <summary>Initializes one monotonic guidance progress adapter.</summary>
		/// <param name="Target">Underlying progress sink.</param>
		public MonotonicGuidanceProgress(IProgress<GuidanceBuildProgress> Target)
		{
			this.Target = Target;
		}

		/// <summary>Reports one planner phase when it advances overall progress.</summary>
		/// <param name="Phase">Planner phase label.</param>
		/// <param name="Completed">Completed units in the active phase.</param>
		/// <param name="Total">Total units in the active phase.</param>
		public void Report(string Phase, int Completed, int Total)
		{
			GuidanceBuildProgress Snapshot = GuidanceBuildProgress.FromPlannerPhase(Phase, Completed, Total);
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

	private const double M2_PER_ACRE = 4046.8564224;

	private const double METERS_PER_YARD = 0.9144;

	private const double METERS_PER_MILE = 1609.344;

	/// <summary>Number of <see cref="M:HaulBuilder.HaulBuilderEngine.Run(HaulBuilder.HaulBuilderOptions,System.IProgress{HaulBuilder.GuidanceBuildProgress},System.Threading.CancellationToken)" /> calls executing in this process.</summary>
	private static int _ActiveRunCount;

	/// <summary>
	/// Factor that turns a ratio into a percentage, for warning text.
	/// </summary>
	private const double PERCENT_PER_UNIT = 100.0;

	/// <summary>
	/// Executes a full haul-planning run and returns typed in-memory results.
	/// </summary>
	/// <param name="Options">Validated production planning options.</param>
	/// <param name="GuidanceProgress">Optional guidance-build progress reporter.</param>
	/// <param name="CancellationToken">Cancellation token observed during guidance construction.</param>
	/// <returns>Structured pipeline outputs and render payloads.</returns>
	/// <exception cref="T:System.ArgumentNullException">Thrown when options is null.</exception>
	/// <exception cref="T:System.ArgumentException">Thrown when required options are invalid.</exception>
	/// <exception cref="T:System.OperationCanceledException">Thrown when guidance construction is cancelled.</exception>
	public HaulBuilderResult Run(HaulBuilderOptions Options, IProgress<GuidanceBuildProgress>? GuidanceProgress = null, CancellationToken CancellationToken = default(CancellationToken))
	{
		if (Options == null)
		{
			throw new ArgumentNullException("Options");
		}
		if (string.IsNullOrWhiteSpace(Options.AgdPath))
		{
			throw new ArgumentException("AGD path is required.", "Options");
		}
		if (!File.Exists(Options.AgdPath))
		{
			throw new ArgumentException("AGD file not found: " + Options.AgdPath, "Options");
		}
		ValidateOptions(Options);
		HaulBuilderOptions Opt = CloneOptions(Options);
		HaulBuilderResult Result = new HaulBuilderResult
		{
			Options = Opt
		};
		Interlocked.Increment(ref _ActiveRunCount);
		Stopwatch TraceClock = Stopwatch.StartNew();
		Exception? TraceFailure = null;
		try
		{
			using (CoveragePlanner.PushMinimumWorkLength(Opt.ResolveMinimumWorkLengthM()))
			{
				using (GuidanceOptions.PushAllowLeaveField(Opt.Guidance.AllowLeaveField))
				{
					using (SmallLoadRules.Push(Opt))
					{
						return RunCore(Opt, Result, GuidanceProgress, CancellationToken);
					}
				}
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
						throw new IOException("Debug trace was not written to " + Opt.DebugTracePath + ".", WriteError);
					}
				}
			}
			if (Interlocked.Decrement(ref _ActiveRunCount) == 0)
			{
				TransitPlanner.ReleaseCaches();
			}
		}
	}

	/// <summary>
	/// Executes the validated haul-planning pipeline under an ambient work-length scope.
	/// </summary>
	/// <param name="Opt">Cloned production options.</param>
	/// <param name="Result">Result object being populated.</param>
	/// <param name="GuidanceProgress">Optional guidance progress reporter.</param>
	/// <param name="CancellationToken">Cancellation token for guidance.</param>
	/// <returns>Completed pipeline result.</returns>
	private HaulBuilderResult RunCore(HaulBuilderOptions Opt, HaulBuilderResult Result, IProgress<GuidanceBuildProgress>? GuidanceProgress, CancellationToken CancellationToken)
	{
		HaulBuilderOptions Opt2 = Opt;
		AgdField Field = Agd.Parse(Opt2.AgdPath);
		if (Field.Skipped > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "WARNING: Skipped {0} unusable AGD rows (missing/zero/short).", Field.Skipped));
		}
		Grid Grid = GridMath.BuildGrid(Field, Opt2.GridSizeFt, Opt2.SwellFactor, Opt2.CutFillRatio, Opt2.MaxDepthMm);
		Result.Field = Field;
		Result.Grid = Grid;
		RoadPadSurface Roads = BeginRoads(Result, Grid, Field, Opt2);
		if (Roads != null)
		{
			// Field cells on a road job are finished to the road tolerance, not the grade band.
			GradeWork.BindRoadTolerance(Grid, Roads, Opt2.ToleranceMm / 1000.0);
		}
		ObstacleField Obstacles = ResolveExclusions(Result, Field, Grid, Opt2);
		double BalanceThreshold = (Obstacles.Active ? double.PositiveInfinity : 0.02);
		BalanceResult BalanceResult = (Result.Balance = Balance.Compute(Grid, "check", BalanceThreshold));
		if (BalanceResult.RelativeImbalance > BalanceThreshold)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "WARNING: cut/fill imbalance {0:0.0}% exceeds {1:0.0}% (supply={2:0.0} BCY, demand={3:0.0} BCY)", BalanceResult.RelativeImbalance * 100.0, BalanceThreshold * 100.0, BalanceResult.TotalSupplyBcy, BalanceResult.TotalDemandBcy));
		}
		FlowField Flow = (Result.Flow = FlowFieldSolver.Compute(Grid));
		Result.PngBytesByName["main"] = Render.RenderPng(Grid, Flow, Opt2.PixelsPerCell, Opt2.FlowArrowStrideCells);
		if (Opt2.SkipHaulPlan)
		{
			if (Roads != null)
			{
				PublishRoadDesign(Result, Grid, Flow, Roads, Opt2);
			}
			Result.Messages.Add("Planning stages skipped because SkipHaulPlan was set.");
			return Result;
		}
		double HeadingDeg = 0.0;
		double ScraperBcy = Opt2.ScraperCapacityLcy / Opt2.SwellFactor;
		HashSet<(int, int)> EdgeCutCells = new HashSet<(int, int)>();
		HashSet<(int, int)> EdgeFillCells = new HashSet<(int, int)>();
		HaulWorkLedger Ledger = HaulWorkLedger.Build(Grid, Opt2.Optimization.GradeToleranceMm);
		if (Roads != null)
		{
			Ledger = Ledger.ReleaseRoadStage(Roads.PanM, Roads.StageCutM);
		}
		FlowRibbonSearch.BeforeCorrectingStage PlaceRoad = null;
		FlowRibbonSearch.BeforeCorrectingStage CloseReserve = null;
		if (Roads != null)
		{
			RoadPadSurface RoadSurface = Roads;
			PlaceRoad = delegate(List<Pass> Passes, double[,] CutLeft, double[,] FillLeft, HaulWorkLedger RoadLedger)
			{
				PlaceRoadBeforeCorrecting(Grid, RoadSurface, Opt2, Passes, CutLeft, FillLeft, RoadLedger);
			};
			CloseReserve = delegate(List<Pass> Passes, double[,] CutLeft, double[,] FillLeft, HaulWorkLedger RoadLedger)
			{
				RoadPadBuild.CloseUnusedReserve(Grid, RoadSurface, Passes, RoadLedger, Opt2);
			};
		}
		HaulOptimizationResult Optimized = FlowRibbonSearch.Optimize(Grid, Flow, Ledger, HaulLaneBuilder.LaneAxis.UserHeading, ScraperBcy, DeferEdgeWork: true, Obstacles, AllowAnyDeferredRemainder: false, Opt2.BladeWidthMm / 1000.0, Opt2.MinimumTurningDiameterFt, Opt2.Optimization.ClusterModeAverageWindow, Opt2.Optimization.ClusterModeLoadFraction, 0, new TimeParams(Opt2.CutSpeedMph, Opt2.LoadedTravelSpeedMph, Opt2.FillSpeedMph, Opt2.UnloadedTravelSpeedMph, Opt2.AccelerationTimeS, Opt2.DecelerationTimeS, Opt2.FieldEfficiency), 0, PlaceRoad, CloseReserve, Opt2.Optimization.FlowLoading, Opt2.Optimization.MaxBladeUpTransitM);
		List<Pass> OptimizedPasses = Optimized.PassResult.Passes;
		StageRouteLedger.Remember(Result, OptimizedPasses);
		HaulPairDistanceRefiner.Result PairRefinement = null;
		if (!OptimizedPasses.Exists((Pass Pass) => Pass.RibbonOrder) && Opt2.Optimization.PairRefinementRounds > 0)
		{
			PairRefinement = HaulPairDistanceRefiner.Refine(OptimizedPasses, Grid, Opt2.Optimization.PairRefinementRounds, HaulPairDistanceRefiner.PairMetric.Centroid, 0, Obstacles);
			OptimizedPasses = PairRefinement.Passes;
		}
		HaulResidualEdgeCompleter.Result EdgeCompletion = null;
		if (!Optimized.EnteredClusterMode)
		{
			EdgeCompletion = HaulResidualEdgeCompleter.Complete(OptimizedPasses, Grid, Flow, Ledger, HaulLaneBuilder.LaneAxis.UserHeading, ScraperBcy, Opt2.Optimization.PairRefinementRounds, HaulPairDistanceRefiner.PairMetric.Centroid, Opt2.BladeWidthMm / 1000.0, GradeReturn: true, Obstacles, Opt2.MinimumTurningDiameterFt);
			foreach (Pass EdgePass in EdgeCompletion.Passes)
			{
				foreach (var cutCell in EdgePass.CutCells)
				{
					EdgeCutCells.Add(cutCell.Cell);
				}
				foreach (var fillCell in EdgePass.FillCells)
				{
					EdgeFillCells.Add(fillCell.Cell);
				}
			}
			OptimizedPasses = OptimizedPasses.Concat(EdgeCompletion.Passes).ToList();
			StageRouteLedger.Remember(Result, EdgeCompletion.Passes);
		}
		HaulMultiRouteExchangeOptimizer.Result MultiRouteExchange = null;
		HaulRouteConsolidationOptimizer.Result RouteConsolidation = null;
		bool FlowRibbonsForConsolidation = OptimizedPasses.Exists((Pass Pass) => Pass.RibbonOrder);
		if (Opt2.Optimization.EnableRouteConsolidation && !FlowRibbonsForConsolidation)
		{
			RouteConsolidation = HaulRouteConsolidationOptimizer.Optimize(OptimizedPasses, Grid, ScraperBcy, Grid.MaxDepthMm / 1000.0, Opt2.BladeWidthMm / 1000.0, GradeReturn: true, Opt2.Optimization.RouteConsolidationGroupSize, Opt2.Optimization.RouteConsolidationMaximumCycles, Obstacles);
			OptimizedPasses = RouteConsolidation.Passes;
			Result.HaulRouteConsolidation = RouteConsolidation;
		}
		if (Opt2.Optimization.EnableMultiRouteExchange)
		{
			MultiRouteExchange = HaulMultiRouteExchangeOptimizer.Optimize(OptimizedPasses, Grid, Grid.MaxDepthMm / 1000.0, Opt2.Optimization.MultiRouteExchangeRounds, Opt2.Optimization.MultiRouteExchangeGroupSize, Opt2.Optimization.MultiRouteExchangeMaximumGroups, 0.0, Opt2.Optimization.MultiRouteExchangeMinimumImprovementM, Opt2.BladeWidthMm / 1000.0, GradeReturn: true, Obstacles);
			OptimizedPasses = MultiRouteExchange.Passes;
			Result.HaulMultiRouteExchange = MultiRouteExchange;
		}
		double LaneM = Opt2.BladeWidthMm / 1000.0;
		IReadOnlyList<HaulDeferredWork> LooseBeforePack = Ledger.BuildDeferredWork(OptimizedPasses, "OPTIMIZER_UNASSIGNED");
		int Extensions = BulkRunExtender.Extend(Grid, OptimizedPasses, LooseBeforePack, ScraperBcy, LaneM);
		bool DidExtend = Extensions > 0;
		Result.BulkExtensionCount = Extensions;
		int PassCountBeforePack = OptimizedPasses.Count;
		double ReachM = SmallLoadRules.ReachMetres(Opt2.Optimization.MultiPassReachFt, Opt2.MinimumTurningDiameterFt);
		object obj = ((Opt2.Roads != null && Opt2.Roads.Count > 0) ? ((object)OptimizedPasses) : ((object)LeftoverPacker.PackPasses(OptimizedPasses, Grid, ScraperBcy, ReachM, Opt2.Optimization.MinTripLoadPct)));
		bool DidPack = obj != OptimizedPasses;
		OptimizedPasses = (List<Pass>)obj;
		if (DidPack)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Leftover packing built {0} loads from short flow, thin-cut, and cluster trips (was {1}).", OptimizedPasses.Count, PassCountBeforePack));
		}
		if (PairRefinement != null || EdgeCompletion != null || RouteConsolidation != null || MultiRouteExchange != null || DidPack || DidExtend)
		{
			IReadOnlyList<HaulDeferredWork> Deferred = PreserveExistingDeferredReasons(Ledger.BuildDeferredWork(OptimizedPasses, "OPTIMIZER_UNASSIGNED"), Optimized.DeferredWork);
			double UnmatchedCutBcy = Deferred.Where((HaulDeferredWork Entry) => Entry.Kind == HaulLaneBuilder.WorkKind.Cut).Sum((HaulDeferredWork Entry) => Entry.VolumeBcy);
			double UnmatchedFillBcy = Deferred.Where((HaulDeferredWork Entry) => Entry.Kind == HaulLaneBuilder.WorkKind.Fill).Sum((HaulDeferredWork Entry) => Entry.VolumeBcy);
			HaulPlanValidation Validation = Ledger.ValidateComplete(OptimizedPasses, ScraperBcy, Grid.MaxDepthMm / 1000.0, Deferred.Count > 0);
			HaulOptimizationResult PreviousOptimized = Optimized;
			Optimized = new HaulOptimizationResult(new PassResult(OptimizedPasses, PreviousOptimized.PassResult.Rounds, UnmatchedCutBcy, UnmatchedFillBcy), Optimized.Axis, Optimized.CutLaneCount, Optimized.FillLaneCount, OptimizedPasses.Sum((Pass Pass) => Pass.LoadBcy), UnmatchedCutBcy, UnmatchedFillBcy, Deferred, Validation, PairRefinement?.Swaps ?? 0, PairRefinement?.BeforeM ?? 0.0, PairRefinement?.AfterM ?? 0.0, 0, 0, EdgeCompletion?.Passes.Count ?? 0, EdgeCompletion?.OmittedCycles ?? 0);
			Optimized.CopyClusterModeFrom(PreviousOptimized);
		}
		if (!Optimized.Validation.Success)
		{
			throw new InvalidOperationException("Optimized haul allocation failed ledger validation: " + string.Join("; ", Optimized.Validation.Issues.Take(10)));
		}
		Result.HaulOptimization = Optimized;
		PassResult PassResult = Optimized.PassResult;
		Result.DeferredWorkSummary = HaulDeferredWorkSummary.Create(Ledger.TotalCutBcy, Ledger.TotalFillBcy, Optimized.UnmatchedCutBcy, Optimized.UnmatchedFillBcy, Optimized.DeferredWork);
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Global haul optimization generated {0} cycles with {1:F3} BCY cut and {2:F3} BCY fill explicitly deferred.", PassResult.Passes.Count, Optimized.UnmatchedCutBcy, Optimized.UnmatchedFillBcy));
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Automatic haul omits {0:F3} BCY of balanced work for manual cleanup ({1:F4}% of required fill); the remaining {2:F3} BCY deferred cut is material surplus.", Result.DeferredWorkSummary.ManualCleanupBcy, Result.DeferredWorkSummary.ManualCleanupPercentOfRequiredFill, Result.DeferredWorkSummary.MaterialSurplusCutBcy));
		if (EdgeCompletion != null)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Residual edge completion retained {0} of {1} generated cycles and left {2} compact-infeasible cycles for manual cleanup.", EdgeCompletion.Passes.Count, EdgeCompletion.GeneratedCycles, EdgeCompletion.OmittedCycles));
		}
		if (Optimized.PairRefinementSwaps > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Equal-load pair refinement accepted {0} swaps and reduced its geometry proxy from {1:F1} m to {2:F1} m.", Optimized.PairRefinementSwaps, Optimized.PairRefinementBeforeM, Optimized.PairRefinementAfterM));
		}
		if (MultiRouteExchange != null && MultiRouteExchange.AcceptedGroups > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Multi-route exchange committed {0} closed groups across {1} routes and reduced its compactness proxy from {2:F1} m to {3:F1} m; exact conservation={4}.", MultiRouteExchange.AcceptedGroups, MultiRouteExchange.RoutesChanged, MultiRouteExchange.BeforeM, MultiRouteExchange.AfterM, MultiRouteExchange.ConservationValidated));
		}
		if (RouteConsolidation != null && RouteConsolidation.RemovedCycles > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Capacity-flexible consolidation removed {0} cycles in {1} attempts and reduced accepted compact-guidance distance from {2:F1} m to {3:F1} m.", RouteConsolidation.RemovedCycles, RouteConsolidation.CandidateAttempts, RouteConsolidation.BeforeGuidanceM, RouteConsolidation.AfterGuidanceM));
		}
		if (Optimized.CompactOmittedCycles > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Compact guidance preflight explicitly deferred {0} of {1} failing cycles for later analysis.", Optimized.CompactOmittedCycles, Optimized.CompactPreflightFailures));
		}
		Result.PassResult = PassResult;
		int ActiveReorderWindow = Opt2.Optimization.RouteReorderWindow;
		Route Route;
		if (Opt2.Optimization.EnableEarlyFullStripBanding)
		{
			HaulRouteBanding.Result Banded = BandProductionRoute(PassResult.Passes, EdgeCutCells, EdgeFillCells, Opt2, Obstacles);
			Route = Banded.Route;
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Early full-strip banding ordered {0} one-strip interior route(s), then {1} other interior route(s), then {2} field-edge route(s), then {3} scrap route(s).", Banded.FullStripCount, Banded.OtherInteriorCount, Banded.EdgeCount, Banded.ScrapCount));
		}
		else
		{
			Route = Routing.SequencePasses(PassResult.Passes, 1500, GradeReturn: true, DirectionAware: true, Opt2.UnloadedTravelSpeedMph, Opt2.TurnSpeedMph, Opt2.MinimumTurningDiameterFt, Obstacles, 8, Opt2.Optimization.OptimizeRouteOrderByDistance);
			if (ActiveReorderWindow > 0)
			{
				Routing.RefineRouteOrder(Route, ActiveReorderWindow, GradeReturn: true, DirectionAware: true, Opt2.UnloadedTravelSpeedMph, Opt2.TurnSpeedMph, Opt2.MinimumTurningDiameterFt, 12, Obstacles, Opt2.Optimization.OptimizeRouteOrderByDistance);
			}
		}
		Result.Messages.Add(Opt2.Optimization.OptimizeRouteOrderByDistance ? "Route order scored by distance (empty hop plus turn arc)." : "Route order scored by transition time.");
		Result.Route = Route;
		GuidancePlanner.BuildResult PrecomputedGuidancePlan = null;
		if (Opt2.Optimization.EnableCycleChainOptimization && !Opt2.SkipGuidance)
		{
			Route BaselineRoute = Route;
			PassResult BaselinePassResult = PassResult;
			TimeParams ChainTimeParameters = new TimeParams(Opt2.CutSpeedMph, Opt2.LoadedTravelSpeedMph, Opt2.FillSpeedMph, Opt2.UnloadedTravelSpeedMph, Opt2.AccelerationTimeS, Opt2.DecelerationTimeS, Opt2.FieldEfficiency);
			HaulCycleChainOptimizer.Result Chain = HaulCycleChainOptimizer.Optimize(Route.OrderedPasses, Grid, Opt2.BladeWidthMm / 1000.0, GradeReturn: true, DirectionAware: true, Opt2.UnloadedTravelSpeedMph, Opt2.TurnSpeedMph, Opt2.MinimumTurningDiameterFt, ChainTimeParameters, Opt2.Optimization.CycleChainRounds, Opt2.Optimization.CycleChainCandidatesPerRoute, Opt2.Optimization.CycleChainMinimumImprovementSeconds, Obstacles);
			PassResult CandidatePassResult = new PassResult(Chain.Passes, PassResult.Rounds, PassResult.UnmatchedCutBcy, PassResult.UnmatchedFillBcy);
			HaulRouteBanding.Result BandedCandidate = null;
			Route CandidateRoute;
			if (Opt2.Optimization.EnableEarlyFullStripBanding)
			{
				BandedCandidate = BandProductionRoute(Chain.Passes, EdgeCutCells, EdgeFillCells, Opt2, Obstacles);
				CandidateRoute = BandedCandidate.Route;
			}
			else
			{
				CandidateRoute = new Route(Enumerable.Range(0, Chain.Passes.Count).ToList(), Chain.Passes, Routing.CalculateDeadhead(Chain.Passes, GradeReturn: true, Obstacles));
				if (ActiveReorderWindow > 0)
				{
					Routing.RefineRouteOrder(CandidateRoute, ActiveReorderWindow, GradeReturn: true, DirectionAware: true, Opt2.UnloadedTravelSpeedMph, Opt2.TurnSpeedMph, Opt2.MinimumTurningDiameterFt, 12, Obstacles, Opt2.Optimization.OptimizeRouteOrderByDistance);
				}
			}
			Result.HaulCycleChainOptimization = Chain;
			if (Chain.AcceptedSwaps > 0)
			{
				GuidanceCostOracle.Result BaselineExact = GuidanceCostOracle.EvaluatePlan(BaselineRoute, Grid, Field, HeadingDeg, Opt2, null, null, CancellationToken);
				GuidanceCostOracle.Result CandidateExact = GuidanceCostOracle.EvaluatePlan(CandidateRoute, Grid, Field, HeadingDeg, Opt2, null, null, CancellationToken);
				if (CandidateExact.Success && (!BaselineExact.Success || CandidateExact.DeterministicSeconds < BaselineExact.DeterministicSeconds - 1E-06))
				{
					Route = CandidateRoute;
					PassResult = (Result.PassResult = CandidatePassResult);
					Result.Route = Route;
					PrecomputedGuidancePlan = CandidateExact.Plan;
					Result.HaulCycleChainPromoted = true;
					ReplaceOptimizationPassResult(Result, PassResult);
					Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Optional field-wide chain refinement promoted {0} whole-fill exchanges after exact guidance improved from {1:F1} s to {2:F1} s.", Chain.AcceptedSwaps, BaselineExact.DeterministicSeconds, CandidateExact.DeterministicSeconds));
					if (BandedCandidate != null)
					{
						Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Early full-strip banding reapplied after chain refinement: {0} one-strip interior route(s), then {1} other interior route(s), then {2} field-edge route(s), then {3} scrap route(s).", BandedCandidate.FullStripCount, BandedCandidate.OtherInteriorCount, BandedCandidate.EdgeCount, BandedCandidate.ScrapCount));
					}
				}
				else
				{
					Route = BaselineRoute;
					PassResult = (Result.PassResult = BaselinePassResult);
					Result.Route = Route;
					PrecomputedGuidancePlan = BaselineExact.Plan;
					Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Optional field-wide chain refinement rejected {0} provisional exchanges because exact guidance did not improve ({1:F1} s baseline, {2:F1} s candidate, candidate success={3}).", Chain.AcceptedSwaps, BaselineExact.DeterministicSeconds, CandidateExact.DeterministicSeconds, CandidateExact.Success));
				}
			}
		}
		if (Opt2.Ponding.Audit || Opt2.Ponding.Optimize)
		{
			Result.Ponding = Ponding.Run(Grid, PassResult.Passes, Route, Opt2.Ponding, Opt2.UnloadedTravelSpeedMph, Opt2.TurnSpeedMph, Opt2.MinimumTurningDiameterFt, Obstacles, (ActiveReorderWindow > 0) ? ActiveReorderWindow : 50);
			PondingRunResult PondingResult = Result.Ponding;
			PondingAuditResult FinalAudit = PondingResult.FinalAudit;
			if (FinalAudit != null && PondingResult.Outlets != null)
			{
				Result.CsvTextByName["ponding"] = Ponding.BuildCsv(FinalAudit, PondingResult.Outlets.Count);
				if (PondingResult.Before != null && PondingResult.After != null && PondingResult.Before != PondingResult.After)
				{
					Result.CsvTextByName["ponding_before"] = Ponding.BuildCsv(PondingResult.Before, PondingResult.Outlets.Count);
				}
				if (Opt2.Ponding.IncludeMap)
				{
					Result.PngBytesByName["ponding"] = Ponding.RenderWorstCheckpointPng(Grid, PondingResult.Outlets, FinalAudit.WorstCheckpoint, Opt2.Ponding.MapPixelsPerCell);
				}
				Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Ponding summary ({0}): penalty={1:F6}->{2:F6}, peak={3:F2} BCY at pass {4}, mean_avg_depth={5:F6} m, max_depth={6:F3} m, outlets={7}, T={8:F1}->{9:F1} s, relocations={10}, analyser_failures={11}, weight={12:F1}.", Opt2.Ponding.ObjectiveMode, PondingResult.Before?.Penalty ?? FinalAudit.Penalty, FinalAudit.Penalty, FinalAudit.PeakVolumeBcy, FinalAudit.WorstCheckpoint.PassIndex, FinalAudit.MeanAveragePondDepthM, FinalAudit.WorstCheckpoint.Metrics.MaxPondDepthM, PondingResult.Outlets.Count, PondingResult.TransitionCostBeforeS, PondingResult.TransitionCostAfterS, PondingResult.RelocationsAccepted, FinalAudit.AnalyserFailures, Opt2.Ponding.Weight));
			}
			Result.Messages.AddRange(PondingResult.Warnings);
			if (Opt2.Ponding.Optimize)
			{
				PrecomputedGuidancePlan = null;
			}
		}
		BuildZoneSequence(Result, Grid, Field, Route, Opt2);
		BuildPairs(Result, Grid, Field, Route, Opt2);
		BuildPivot(Result, Grid, Route, Obstacles, Opt2);
		// Short hauls and hauls with no cut above the grade tolerance are not guided.
		double GradeM = Opt2.Optimization.GradeToleranceMm > 0.0 ? Opt2.Optimization.GradeToleranceMm / 1000.0 : 0.0;
		int EarlyUnpublished = (Route == null) ? 0 : MinimumLoadGate.Drop(Route, ScraperBcy, Opt2.Optimization.MinTripLoadPct, GradeM);
		if (EarlyUnpublished > 0)
		{
			PrecomputedGuidancePlan = null;
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Minimum load {0:P0} left {1} hauls unpublished before guidance. Their cells stay on the grid.", Opt2.Optimization.MinTripLoadPct, EarlyUnpublished));
		}
		// Residue above the grade tolerance is swept into hauls that meet the same minimum.
		int SweepPasses = 0;
		if (Route != null)
		{
			for (int Round = 0; Round < 4; Round += 1)
			{
				List<Pass> Built = ResidueSweep.Collect(Grid, Route, Opt2);
				if (Built.Count == 0)
				{
					break;
				}

				Route.OrderedPasses.AddRange(Built);
				Route.Order = Enumerable.Range(0, Route.OrderedPasses.Count).ToList();
				StageRouteLedger.Remember(Result, Built);
				SweepPasses += Built.Count;
			}
		}
		if (SweepPasses > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Sweep-up built {0} hauls from scraper residue above the grade tolerance.", SweepPasses));
		}
		if (Opt2.SkipGuidance)
		{
			Result.Messages.Add("Exact production guidance skipped because SkipGuidance was set; metrics use TimeModel estimates until guidance is built.");
		}
		else
		{
			BuildGuidance(Result, Grid, Field, Route, Obstacles, HeadingDeg, Opt2, PrecomputedGuidancePlan, GuidanceProgress, CancellationToken);
		}
		if (Roads != null)
		{
			FinishRoads(Result, Grid, Flow, Roads, Opt2, PassResult, Route);
		}
		// A haul may hold several cut pieces. Only a gap past the blade-up cap starts another haul.
		// The first guidance stays on the original hauls, so a short piece is not dropped.
		BladeUpHaulBudget.Report BladeUp = (Result.Route == null) ? null : BladeUpHaulBudget.Apply(Result.Route, Grid, Opt2.Optimization.MaxBladeUpTransitM, Opt2.BladeWidthMm / 1000.0, Opt2.MinimumTurningDiameterFt);
		if (BladeUp != null)
		{
			Result.Messages.Add(BladeUp.Line());
		}
		// A haul under the minimum load is not a scraper load. Its cells stay off the route.
		int Unpublished = (Result.Route == null) ? 0 : MinimumLoadGate.Drop(Result.Route, ScraperBcy, Opt2.Optimization.MinTripLoadPct, GradeM);
		if (Unpublished > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Minimum load {0:P0} left {1} hauls unpublished. Their cells stay on the grid.", Opt2.Optimization.MinTripLoadPct, Unpublished));
		}
		// A split can put residue back on the grid. Sweep it once more before the redraw.
		int LateSweep = 0;
		if (Result.Route != null)
		{
			for (int Round = 0; Round < 4; Round += 1)
			{
				List<Pass> Built = ResidueSweep.Collect(Grid, Result.Route, Opt2);
				if (Built.Count == 0)
				{
					break;
				}

				Result.Route.OrderedPasses.AddRange(Built);
				Result.Route.Order = Enumerable.Range(0, Result.Route.OrderedPasses.Count).ToList();
				StageRouteLedger.Remember(Result, Built);
				LateSweep += Built.Count;
			}
		}
		if (LateSweep > 0)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Sweep-up built {0} more hauls after the blade-up split.", LateSweep));
		}
		if ((((BladeUp != null) && BladeUp.Changed) || (Unpublished > 0) || (LateSweep > 0)) && !Opt2.SkipGuidance && (Result.LifecycleGuidance != null))
		{
			GuidancePlanner.BuildResult Redrawn = GuidancePlanner.ResequencePublished(Result.Route, Grid, Field, HeadingDeg, Opt2, CancellationToken);
			Result.LifecycleGuidance = Redrawn.Lifecycle;
			Result.DetailedGuidanceTime = Redrawn.Timing;
			Result.Guidance = Redrawn.Guidance;
			Result.GuidancePoints.Clear();
			Result.GuidancePoints.AddRange(Redrawn.Guidance.Points);
			if (Opt2.IncludeGuidancePng)
			{
				Result.PngBytesByName["guidance"] = Render.RenderGuidancePng(Grid, Redrawn.Guidance.Points, Opt2.PixelsPerCell, Opt2.BladeWidthMm / 1000.0, Result.Route.OrderedPasses);
			}
			BuildRouteGuidanceImages(Result, Grid, Opt2);
			PublishDrivability(Result, Opt2);
		}
		PublishRouteSoilBalance(Result, Grid);
		BuildTimingAndMetrics(Result, Grid, PassResult, Route, HeadingDeg, Opt2);
		BuildAnimations(Result, Grid, Route, Opt2);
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
		StageRouteLedger.Finish(Result);
		List<string> CycleFailures = HaulCycleCheck.FindViolations(Result, Grid);
		for (int FailureIndex = 0; FailureIndex < CycleFailures.Count; FailureIndex++)
		{
			Result.Messages.Add(CycleFailures[FailureIndex]);
		}
		HaulCycleCheck.Verify(Result, Grid);
		if ((Roads != null) && (Result.PassResult != null))
		{
			RoadPadBuild.TrimExcessFill(Grid.Existing, Grid, Roads, Result.PassResult.Passes, Opt2.ToleranceMm / 1000.0);
			RoadPadBuild.RequireFinish(Grid.Existing, Grid, Roads, Result.PassResult.Passes, Opt2.ToleranceMm);
		}
		return Result;
	}

	/// <summary>
	/// Empties every published route's bowl and warns where cut still does not match spread.
	/// Tests throw. Designer keeps the plan and shows the warning.
	/// </summary>
	/// <param name="Result">Run that receives the warning list.</param>
	/// <param name="Grid">Field grid for the bank-volume conversion.</param>
	private static void PublishRouteSoilBalance(HaulBuilderResult Result, Grid Grid)
	{
		if (Result.Route == null || Result.Route.OrderedPasses == null)
		{
			Result.RouteBalanceIssues = new List<RouteSoilIssue>();
			return;
		}
		RouteSoilBalance.CloseBowls(Result.Route.OrderedPasses, Grid);
		Result.Route.Order = Enumerable.Range(0, Result.Route.OrderedPasses.Count).ToList();
		if (Result.PassResult != null && Result.PassResult.Passes != Result.Route.OrderedPasses)
		{
			Result.PassResult.Passes.Clear();
			Result.PassResult.Passes.AddRange(Result.Route.OrderedPasses);
		}
		List<RouteSoilIssue> Issues = (Result.RouteBalanceIssues = RouteSoilBalance.Check(Result.Route.OrderedPasses, Grid));
		foreach (RouteSoilIssue Issue3 in Issues)
		{
			Result.Messages.Add(Issue3.Warning);
		}
		double BowlBcy = 0.0;
		if (Result.Options != null && Result.Options.SwellFactor > 0.0)
		{
			BowlBcy = Result.Options.ScraperCapacityLcy / Result.Options.SwellFactor;
		}
		List<RouteSoilIssue> Tiny = (Result.TinyLoadIssues = RouteSoilBalance.FindTinyLoads(Result.Route.OrderedPasses, Grid, BowlBcy));
		foreach (RouteSoilIssue Issue2 in Tiny)
		{
			Result.Messages.Add(Issue2.Warning);
		}
		if (!RouteSoilBalance.ThrowOnImbalance || Issues.Count <= 0)
		{
			return;
		}
		throw new InvalidOperationException(string.Join("; ", Issues.ConvertAll((RouteSoilIssue Issue) => Issue.Warning)));
	}

	/// <summary>Rebinds allocation diagnostics to a transactionally promoted pass set.</summary>
	private static void ReplaceOptimizationPassResult(HaulBuilderResult Result, PassResult PassResult)
	{
		if (Result.HaulOptimization != null)
		{
			HaulOptimizationResult Previous = Result.HaulOptimization;
			Result.HaulOptimization = new HaulOptimizationResult(PassResult, Previous.Axis, Previous.CutLaneCount, Previous.FillLaneCount, Previous.TotalAssignedBcy, Previous.UnmatchedCutBcy, Previous.UnmatchedFillBcy, Previous.DeferredWork, Previous.Validation, Previous.PairRefinementSwaps, Previous.PairRefinementBeforeM, Previous.PairRefinementAfterM, Previous.CompactPreflightFailures, Previous.CompactOmittedCycles, Previous.EdgeCompletionCycles, Previous.EdgeOmittedCycles);
			Result.HaulOptimization.CopyClusterModeFrom(Previous);
		}
	}

	/// <summary>
	/// Resolves exclusions.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Field">The field used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Options">Configuration controlling the operation.</param>
	/// <returns>The resulting exclusions.</returns>
	private static ObstacleField ResolveExclusions(HaulBuilderResult Result, AgdField Field, Grid Grid, HaulBuilderOptions Options)
	{
		if (Options.ExcludePolygonSpecs.Count <= 0)
		{
			return Obstacles.EMPTY_OBSTACLES;
		}
		List<List<(double, double)>> Rings = ParsePolygonSpecs(Options.ExcludePolygonSpecs);
		List<List<(double, double)>> RingsXy = new List<List<(double, double)>>();
		foreach (List<(double, double)> Ring in Rings)
		{
			RingsXy.Add(Agd.ProjectLatlonRing(Ring));
		}
		GridMath.ApplyExclusions(Grid, RingsXy);
		double ClearanceM = Options.EquipmentWidthFt * 0.3048 / 2.0;
		ObstacleField result = ObstacleField.FromRings(Grid.Exclusions, ClearanceM);
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Applied {0} exclusion polygon(s).", Rings.Count));
		return result;
	}

	/// <summary>
	/// Builds zone sequence.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Field">The field used by the operation.</param>
	/// <param name="Route">The route used by the operation.</param>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void BuildZoneSequence(HaulBuilderResult Result, Grid Grid, AgdField Field, Route Route, HaulBuilderOptions Options)
	{
		if (Options.ZoneCount > 0)
		{
			List<ZoneStep> Steps = Sequence.SequenceCutZones(Grid, Field, Route, Options.ZoneCount, Options.RandomSeed);
			Result.ZoneSteps.AddRange(Steps);
			if (Steps.Count > 0)
			{
				string Csv = BuildZoneCsv(Steps);
				Result.CsvTextByName["zone_sequence"] = Csv;
				byte[] Overlay = Render.OverlayZoneWaypoints(Result.PngBytesByName["main"], Grid, Steps, Options.PixelsPerCell);
				Result.PngBytesByName["main_with_zones"] = Overlay;
			}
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
	private static void BuildPairs(HaulBuilderResult Result, Grid Grid, AgdField Field, Route Route, HaulBuilderOptions Options)
	{
		TimeParams TimeParams = new TimeParams(Options.CutSpeedMph, Options.LoadedTravelSpeedMph, Options.FillSpeedMph, Options.UnloadedTravelSpeedMph, Options.AccelerationTimeS, Options.DecelerationTimeS, Options.FieldEfficiency);
		double TotalCutBcyBefore = 0.0;
		double TotalFillBcyBefore = 0.0;
		for (int Iter = 0; Iter < Route.OrderedPasses.Count; Iter++)
		{
			Pass Pass = Route.OrderedPasses[Iter];
			double RouteTimeS = TimeModel.EstimatePassTime(Grid, Pass, TimeParams);
			Result.CutFillPairs.Add(new CutFillPair(Iter + 1, Pass.LoadBcy, Pass.HaulDistanceM, Pass.CutStartXy, Pass.CutEndXy, Pass.FillStartXy, Pass.FillEndXy, TotalCutBcyBefore, TotalFillBcyBefore, RouteTimeS));
			TotalCutBcyBefore += TimeModel.PassCutBcy(Grid, Pass);
			TotalFillBcyBefore += TimeModel.PassFillBcy(Grid, Pass);
		}
		if (Options.IncludeCutFillPairCsv)
		{
			Result.CsvTextByName["cut_fill_pairs"] = BuildPairsCsv(Result.CutFillPairs, Field);
		}
		if (Options.IncludeCutFillPairPng)
		{
			Result.PngBytesByName["cut_fill_pairs"] = Render.RenderPassPairsPng(Grid, Route.OrderedPasses, Options.PixelsPerCell);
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
	private static void BuildGuidance(HaulBuilderResult Result, Grid Grid, AgdField Field, Route Route, ObstacleField Obstacles, double HeadingDeg, HaulBuilderOptions Options, GuidancePlanner.BuildResult? PrecomputedPlan = null, IProgress<GuidanceBuildProgress>? GuidanceProgress = null, CancellationToken CancellationToken = default(CancellationToken))
	{
		HaulBuilderResult Result2 = Result;
		MonotonicGuidanceProgress MonotonicProgress = ((GuidanceProgress == null) ? null : new MonotonicGuidanceProgress(GuidanceProgress));
		Action<string, int, int> PlannerProgress = ((MonotonicProgress == null) ? null : new Action<string, int, int>(MonotonicProgress.Report));
		GuidancePlanner.BuildResult Plan = PrecomputedPlan ?? GuidancePlanner.Build(Route, Grid, Field, HeadingDeg, Options, PlannerProgress, delegate(string Message)
		{
			Result2.Messages.Add(Message);
		}, CancellationToken);
		if (Obstacles.Active)
		{
			GuidanceObstacleRouter.Result StaticRouting;
			(Plan, StaticRouting) = GuidancePlanner.ApplyObstacleRouting(Plan, Route, Grid, Field, HeadingDeg, Options, Obstacles);
			Result2.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Guidance routed {0} blade-up move(s) around exclusion polygons; {1} high-risk move(s) require manual control; added distance {2:F1} m.", StaticRouting.StaticDetourCount, StaticRouting.ManualMoveCount, StaticRouting.AddedDistanceM));
		}
		Dictionary<int, ObstacleField> GuidanceArmObstacles = ToGuidanceObstacleFields(Result2.ArmObstacles);
		if (GuidanceArmObstacles != null && GuidanceArmObstacles.Count > 0)
		{
			double BeforePivotS = Plan.Timing.TotalSeconds;
			Result2.PivotExtraHaulM = CalculatePivotExtraHaulM(Route, Obstacles, GuidanceArmObstacles);
			GuidanceObstacleRouter.Result PivotRouting;
			(Plan, PivotRouting) = GuidancePlanner.ApplyObstacleRouting(Plan, Route, Grid, Field, HeadingDeg, Options, Obstacles, GuidanceArmObstacles);
			Result2.PivotAddedTimeS = Math.Max(0.0, Plan.Timing.TotalSeconds - BeforePivotS);
			Result2.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Guidance routed {0} blade-up move(s) around the parked pivot arm; {1} high-risk move(s) require manual control; added {2:F1} m and {3:F1} s.", PivotRouting.PivotDetourCount, PivotRouting.ManualMoveCount, PivotRouting.AddedDistanceM, Result2.PivotAddedTimeS));
		}
		Plan = AppendDeferredCleanupRoutes(Result2, Plan, Grid, Field, Route, HeadingDeg, Options, PlannerProgress, CancellationToken);
		AppendUnsequencedEarthwork(Result2, Route, Plan.UnsequencedEarthwork);
		GuidanceResult Guidance = Plan.Guidance;
		Result2.Guidance = Guidance;
		Result2.GuidancePoints.Clear();
		Result2.GuidancePoints.AddRange(Guidance.Points);
		Result2.LifecycleGuidance = Plan.Lifecycle;
		Result2.FailedRouteCount = Plan.FailedRouteCount;
		Result2.RepackedRouteCount = Plan.RepackedRouteCount;
		Result2.Unroutable = new List<UnroutableWork>(Plan.Unroutable);
		PublishFinishing(Result2, Grid, Plan.FinishingCells);
		PublishDrivability(Result2, Options);
		if (Plan.FailedRouteCount > 0)
		{
			Result2.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Guidance could not build {0} route(s). Their soil was packed again into {1} route(s).", Plan.FailedRouteCount, Plan.RepackedRouteCount));
		}
		foreach (UnroutableWork Item in Plan.Unroutable)
		{
			Result2.Messages.Add(Item.Line);
		}
		Result2.DetailedGuidanceTime = Plan.Timing;
		if (Options.IncludeGuidanceCsv)
		{
			Result2.CsvTextByName["guidance"] = BuildGuidanceCsv(Guidance.Points);
		}
		if (Options.IncludeGuidancePng)
		{
			Result2.PngBytesByName["guidance"] = Render.RenderGuidancePng(Grid, Guidance.Points, Options.PixelsPerCell, Options.BladeWidthMm / 1000.0, Result2.Route?.OrderedPasses);
		}
		BuildPairSamples(Result2, Grid, Guidance.Points, Options);
		BuildRouteGuidanceImages(Result2, Grid, Options);
		BuildRouteTriplets(Result2, Grid, Options);
	}

	/// <summary>
	/// Puts packed trips the sequencer could not draw onto the published route.
	/// The finish check reads that route. The trips are added after cleanup so they are not shaved off.
	/// </summary>
	/// <param name="Result">Run whose pass list is published.</param>
	/// <param name="Route">Route guidance was drawn for. Used when the result has not replaced it.</param>
	/// <param name="Earthwork">Trips to append. Empty does nothing.</param>
	private static void AppendUnsequencedEarthwork(HaulBuilderResult Result, Route Route, List<Pass> Earthwork)
	{
		if (Earthwork != null && Earthwork.Count != 0)
		{
			List<Pass> Published = ((Result.PassResult != null) ? Result.PassResult.Passes : null);
			if (Published == null)
			{
				Published = ((Result.Route != null) ? Result.Route.OrderedPasses : Route.OrderedPasses);
			}
			Published.AddRange(Earthwork);
			if (Result.Route != null && Result.Route.OrderedPasses != Published)
			{
				Result.Route.OrderedPasses.AddRange(Earthwork);
			}
			if (Result.Route != null && Result.Route.OrderedPasses == Published)
			{
				Result.Route.Order = Enumerable.Range(0, Published.Count).ToList();
			}
			else if (Result.Route != null)
			{
				Result.Route.Order = Enumerable.Range(0, Result.Route.OrderedPasses.Count).ToList();
			}
		}
	}

	/// <summary>
	/// The sweep passes that were built at the end of the cleanup list.
	/// </summary>
	/// <param name="Cleanup">Cleanup cycles.</param>
	/// <returns>Those passes. Empty when there is no sweep.</returns>
	private static HashSet<Pass> SweepTail(HaulDeferredCleanupCompleter.Result Cleanup)
	{
		HashSet<Pass> Tail = new HashSet<Pass>();
		int Count = Math.Max(0, Math.Min(Cleanup.OrderedTailCount, Cleanup.Passes.Count));
		for (int Index = Cleanup.Passes.Count - Count; Index < Cleanup.Passes.Count; Index++)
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
	private static void PinSweepTail(HaulDeferredCleanupCompleter.Result Cleanup, HashSet<Pass> SweepPasses)
	{
		if (SweepPasses == null || SweepPasses.Count == 0)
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
	private static Route RouteCleanupPasses(HaulDeferredCleanupCompleter.Result Cleanup, HaulBuilderOptions Options)
	{
		int Tail = Math.Max(0, Math.Min(Cleanup.OrderedTailCount, Cleanup.Passes.Count));
		int HeadCount = Cleanup.Passes.Count - Tail;
		List<Pass> Ordered = new List<Pass>();
		double DeadheadM = 0.0;
		if (HeadCount > 0)
		{
			Route HeadRoute = Routing.SequencePasses(Cleanup.Passes.GetRange(0, HeadCount), 1500, GradeReturn: true, DirectionAware: true, Options.UnloadedTravelSpeedMph, Options.TurnSpeedMph, Options.MinimumTurningDiameterFt, Obstacles.EMPTY_OBSTACLES, 8, Options.Optimization.OptimizeRouteOrderByDistance);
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
			for (int Index = 1; Index < TailPasses.Count; Index++)
			{
				DeadheadM += Hop(TailPasses[Index - 1], TailPasses[Index]);
			}
			Ordered.AddRange(TailPasses);
		}
		return new Route(Enumerable.Range(0, Ordered.Count).ToList(), Ordered, DeadheadM);
	}

	/// <summary>Straight distance from one trip's fill to the next trip's cut.</summary>
	/// <param name="From">Trip that was just spread.</param>
	/// <param name="To">Trip that cuts next.</param>
	/// <returns>Metres.</returns>
	private static double Hop(Pass From, Pass To)
	{
		double num = To.CutStartXy.X - From.FillEndXy.X;
		double Dy = To.CutStartXy.Y - From.FillEndXy.Y;
		return Math.Sqrt(num * num + Dy * Dy);
	}

	/// <summary>
	/// Removes deferred rows that were handed to finishing, so they are not counted twice.
	/// </summary>
	/// <param name="Deferred">Deferred list. Rows are removed in place.</param>
	/// <param name="Finishing">Cells the finishing pass took.</param>
	private static void DropFinishing(List<HaulDeferredWork> Deferred, IReadOnlyList<FinishingCell> Finishing)
	{
		if (Deferred == null || Finishing == null || Finishing.Count == 0)
		{
			return;
		}
		HashSet<(HaulLaneBuilder.WorkKind Kind, int Bx, int By)> Taken = new HashSet<(HaulLaneBuilder.WorkKind, int, int)>();
		foreach (FinishingCell Cell in Finishing)
		{
			Taken.Add((Cell.Kind, Cell.Bx, Cell.By));
		}
		Deferred.RemoveAll((HaulDeferredWork Entry) => Taken.Contains((Entry.Kind, Entry.Cell.Bx, Entry.Cell.By)));
	}

	/// <summary>
	/// Records every cell handed to finishing, and the deepest of them.
	/// </summary>
	/// <param name="Result">Run that receives the list and the messages.</param>
	/// <param name="Grid">Field grid for the bank-volume conversion.</param>
	/// <param name="Extra">Cells handed over without a scraper route.</param>
	private static void PublishFinishing(HaulBuilderResult Result, Grid Grid, IReadOnlyList<FinishingCell> Extra)
	{
		List<FinishingCell> Cells = new List<FinishingCell>();
		HashSet<(HaulLaneBuilder.WorkKind Kind, int Bx, int By)> Seen = new HashSet<(HaulLaneBuilder.WorkKind, int, int)>();
		if (Extra != null)
		{
			foreach (FinishingCell item in Extra)
			{
				Add(item);
			}
		}
		if (Result.Route != null && Grid != null)
		{
			double CutPer = Grid.AreaM2 * 1.30795061931439;
			double FillPer = CutPer * Grid.Compaction;
			foreach (Pass Pass in Result.Route.OrderedPasses)
			{
				if (!Pass.Finishing)
				{
					continue;
				}
				foreach (var Entry2 in Pass.CutCells)
				{
					Add(new FinishingCell(Entry2.Cell.Bx, Entry2.Cell.By, HaulLaneBuilder.WorkKind.Cut, Entry2.DepthM, Entry2.DepthM * CutPer));
				}
				foreach (var Entry in Pass.FillCells)
				{
					Add(new FinishingCell(Entry.Cell.Bx, Entry.Cell.By, HaulLaneBuilder.WorkKind.Fill, Entry.DepthM, Entry.DepthM * FillPer));
				}
			}
		}
		Cells.Sort(delegate(FinishingCell Left, FinishingCell Right)
		{
			int num = Left.By.CompareTo(Right.By);
			if (num != 0)
			{
				return num;
			}
			int num2 = Left.Bx.CompareTo(Right.Bx);
			return (num2 != 0) ? num2 : Left.Kind.CompareTo(Right.Kind);
		});
		Result.FinishingCells = Cells;
		double Total = 0.0;
		double MaxDepth = 0.0;
		foreach (FinishingCell Cell3 in Cells)
		{
			Total += Cell3.VolumeBcy;
			if (Cell3.DepthM > MaxDepth)
			{
				MaxDepth = Cell3.DepthM;
			}
		}
		Result.FinishingHandedBcy = Total;
		Result.FinishingMaxDepthM = MaxDepth;
		if (!(Total > 0.0))
		{
			return;
		}
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Land plane holds {0:F3} BCY inside the grade tolerance. Deepest of those cells {1:F1} mm.", Total, MaxDepth * 1000.0));
		foreach (FinishingCell Cell2 in Cells)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Finishing {0} cell ({1},{2}) {3:F3} BCY, depth {4:F1} mm.", (Cell2.Kind == HaulLaneBuilder.WorkKind.Cut) ? "cut" : "fill", Cell2.Bx, Cell2.By, Cell2.VolumeBcy, Cell2.DepthM * 1000.0));
		}
		void Add(FinishingCell Cell)
		{
			if (!(Cell.DepthM > 0.0) || !Seen.Add((Cell.Kind, Cell.Bx, Cell.By)))
			{
				return;
			}
			// A road cell past the road tolerance is residue. Other cells use the grade band.
			double BandM = SmallLoadRules.IsRoadCell(Cell.By, Cell.Bx) && (SmallLoadRules.RoadToleranceM > 0.0)
				? SmallLoadRules.RoadToleranceM
				: (SmallLoadRules.IsActive ? SmallLoadRules.GradeToleranceM : SmallLoadRules.LandPlaneMaxMoveM);
			if ((BandM > 0.0) && (Cell.DepthM > BandM + 1e-6))
			{
				return;
			}
			Cells.Add(Cell);
		}
	}

	/// <summary>
	/// Samples every guided route. Tests throw. Designer keeps the plan and lists the routes.
	/// </summary>
	/// <param name="Result">Run that receives the warning list.</param>
	/// <param name="Options">Production options. The turning diameter is the radius limit.</param>
	private static void PublishDrivability(HaulBuilderResult Result, HaulBuilderOptions Options)
	{
		double RadiusM = ((Options != null && Options.MinimumTurningDiameterFt > 0.0) ? Options.MinimumTurningDiameterFt : 45.0) * 0.5 * 0.3048;
		List<DrivabilityIssue> Issues = (Result.DrivabilityIssues = DrivabilityCheck.Check(Result.LifecycleGuidance, RadiusM));
		foreach (DrivabilityIssue Issue2 in Issues)
		{
			Result.Messages.Add(Issue2.Warning);
		}
		if (DrivabilityCheck.ThrowOnViolation && Issues.Count > 0)
		{
			throw new InvalidOperationException(string.Join("; ", Issues.ConvertAll((DrivabilityIssue Issue) => Issue.Warning)));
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
	private static GuidancePlanner.BuildResult GuideSettledRoute(HaulBuilderResult Result, List<Pass> Passes, Grid Grid, AgdField Field, double HeadingDeg, HaulBuilderOptions Options, double DeadheadM, Action<string, int, int>? PlannerProgress, CancellationToken CancellationToken)
	{
		HaulBuilderResult Result2 = Result;
		Route Settled = new Route(Enumerable.Range(0, Passes.Count).ToList(), Passes, DeadheadM);
		GuidancePlanner.BuildResult Built = GuidancePlanner.Build(Settled, Grid, Field, HeadingDeg, Options, PlannerProgress, delegate(string Message)
		{
			Result2.Messages.Add(Message);
		}, CancellationToken);
		Result2.Route = Settled;
		if (Result2.PassResult != null)
		{
			Result2.PassResult = new PassResult(Settled.OrderedPasses, Result2.PassResult.Rounds, Result2.PassResult.UnmatchedCutBcy, Result2.PassResult.UnmatchedFillBcy);
		}
		int CleanupCount = 0;
		double CleanupBcy = 0.0;
		foreach (Pass Pass in Settled.OrderedPasses)
		{
			if (Pass.Finishing || Pass.SoilSource == RouteSoilSource.Cleanup || Pass.SoilSource == RouteSoilSource.Packing)
			{
				CleanupCount++;
				CleanupBcy += Pass.LoadBcy;
			}
		}
		Result2.CleanupRouteCount = CleanupCount;
		Result2.CleanupRouteBcy = CleanupBcy;
		Result2.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Speck routes joined earlier passes. Guidance was rebuilt for {0} route(s).", Settled.OrderedPasses.Count));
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
	private static GuidancePlanner.BuildResult AppendDeferredCleanupRoutes(HaulBuilderResult Result, GuidancePlanner.BuildResult Plan, Grid Grid, AgdField Field, Route Route, double HeadingDeg, HaulBuilderOptions Options, Action<string, int, int>? PlannerProgress, CancellationToken CancellationToken)
	{
		HaulBuilderResult Result2 = Result;
		FlowField Flow = Result2.Flow ?? throw new InvalidOperationException("Deferred cleanup requires a computed flow field.");
		double ScraperBcy = Options.ScraperCapacityLcy / Options.SwellFactor;
		HaulDeferredCleanupCompleter.Result Cleanup = HaulDeferredCleanupCompleter.Complete(Plan.Passes, Grid, Flow, ScraperBcy, Obstacles.EMPTY_OBSTACLES, Options.Optimization.GradeToleranceMm, Options.MinimumTurningDiameterFt, CleanupSweeps.ApproachHeadingDeg(Route.OrderedPasses, Grid));
		StageRouteLedger.Remember(Result2, Cleanup.Passes);
		Result2.GuidanceSequenceFailureCount = Plan.Passes.Count((LifecyclePlanner.PassPlan PassPlan) => PassPlan.DeferredEntirePass);
		Result2.UnsequenceablePassCount = Result2.GuidanceSequenceFailureCount;
		List<HaulDeferredWork> StillDeferred = new List<HaulDeferredWork>(Cleanup.RemainingDeferred);
		StillDeferred.AddRange(BuildUnrecordedDeferred(Grid, Plan.Passes));
		StillDeferred = RelabelUnpairedMinimumLength(Plan, StillDeferred);
		if (Cleanup.Passes.Count == 0)
		{
			DropFinishing(StillDeferred, Cleanup.Finishing);
			Plan.FinishingCells.AddRange(Cleanup.Finishing);
			RecordGuidanceDeferredWork(Result2, Grid, Plan, StillDeferred, 0, AppendPlanShortLists: false);
			return Plan;
		}
		HashSet<Pass> SweepPasses = SweepTail(Cleanup);
		int HeadPassCount = Route.OrderedPasses.Count;
		List<Pass> OneSided;
		List<Pass> StrippedMain = StripAllocatedCellsFromPasses(Route.OrderedPasses, Cleanup.CutCells, Cleanup.FillCells, Grid, out OneSided);
		RouteSoilBalance.GiveRemainder(Cleanup.Passes, OneSided, Grid);
		if (Cleanup.Passes.Count == 0)
		{
			StrippedMain.AddRange(OneSided);
		}
		RouteSoilBalance.CloseBowls(StrippedMain, Grid, Cleanup.FillCells);
		RouteSoilBalance.CloseBowls(Cleanup.Passes, Grid);
		List<Pass> Draft = new List<Pass>(StrippedMain);
		Draft.AddRange(Cleanup.Passes);
		HashSet<Pass> MainRefs = new HashSet<Pass>(StrippedMain);
		double BowlBcy = Options.ScraperCapacityLcy / Math.Max(Options.SwellFactor, 1E-06);
		double ReachM = SmallLoadRules.ReachMetres(Options.Optimization.MultiPassReachFt, Options.MinimumTurningDiameterFt);
		SpeckSettler.Settle(Draft, Grid, BowlBcy, ReachM, SmallLoadRules.LandPlaneMaxMoveM);
		bool MainChanged = false;
		foreach (Pass MainPass in StrippedMain)
		{
			if (!Draft.Contains(MainPass))
			{
				MainChanged = true;
				break;
			}
		}
		if (MainChanged)
		{
			GuidancePlanner.BuildResult buildResult = GuideSettledRoute(Result2, Draft, Grid, Field, HeadingDeg, Options, Route.TotalDeadheadM, PlannerProgress, CancellationToken);
			buildResult.FinishingCells.AddRange(Cleanup.Finishing);
			buildResult.UnsequencedEarthwork.AddRange(Plan.UnsequencedEarthwork);
			return buildResult;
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
			RecordGuidanceDeferredWork(Result2, Grid, Plan, StillDeferred, 0, AppendPlanShortLists: false);
			return Plan;
		}
		PinSweepTail(Cleanup, SweepPasses);
		Route CleanupRoute = RouteCleanupPasses(Cleanup, Options);
		HaulBuilderOptions CleanupOptions = CloneOptions(Options);
		GuidancePlanner.BuildResult CleanupPlan = GuidancePlanner.Build(CleanupRoute, Grid, Field, HeadingDeg, CleanupOptions, PlannerProgress, delegate(string Message)
		{
			Result2.Messages.Add(Message);
		}, CancellationToken);
		List<Pass> CombinedPasses = StrippedMain.Concat(CleanupRoute.OrderedPasses).ToList();
		double LinkDeadheadM = 0.0;
		if (StrippedMain.Count > 0 && CleanupRoute.OrderedPasses.Count > 0)
		{
			Pass LastMain = StrippedMain[StrippedMain.Count - 1];
			Pass pass = CleanupRoute.OrderedPasses[0];
			double Dx = pass.CutStartXy.X - LastMain.FillEndXy.X;
			double Dy = pass.CutStartXy.Y - LastMain.FillEndXy.Y;
			LinkDeadheadM = Math.Sqrt(Dx * Dx + Dy * Dy);
		}
		Route CombinedRoute = new Route(Enumerable.Range(0, CombinedPasses.Count).ToList(), CombinedPasses, Route.TotalDeadheadM + CleanupRoute.TotalDeadheadM + LinkDeadheadM);
		Result2.Route = CombinedRoute;
		if (Result2.PassResult != null)
		{
			Result2.PassResult = new PassResult(CombinedPasses, Result2.PassResult.Rounds, Result2.PassResult.UnmatchedCutBcy, Result2.PassResult.UnmatchedFillBcy);
		}
		GuidancePlanner.BuildResult buildResult2 = GuidancePlanner.Concatenate(Plan, CleanupPlan, CombinedRoute, Grid, Field, HeadingDeg, Options, HeadPassCount);
		Result2.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Appended {0} end-of-job cleanup haul route(s) grouping deferred scraps by area ({1:F3} BCY).", CleanupRoute.OrderedPasses.Count, Cleanup.AssignedCutBcy));
		Result2.CleanupRouteCount = CleanupRoute.OrderedPasses.Count;
		Result2.CleanupRouteBcy = Cleanup.AssignedCutBcy;
		Result2.UnsequenceablePassCount = CleanupPlan.Passes.Count((LifecyclePlanner.PassPlan PassPlan) => PassPlan.DeferredEntirePass);
		StillDeferred.AddRange(BuildUnrecordedDeferred(Grid, CleanupPlan.Passes));
		DropFinishing(StillDeferred, Cleanup.Finishing);
		buildResult2.FinishingCells.AddRange(Cleanup.Finishing);
		RecordGuidanceDeferredWork(Result2, Grid, CleanupPlan, StillDeferred, CleanupRoute.OrderedPasses.Count);
		return buildResult2;
	}

	/// <summary>
	/// Builds deferred entries for depth that one guidance build neither
	/// drove nor listed as deferred.
	/// </summary>
	/// <param name="Grid">Field grid for volume conversion.</param>
	/// <param name="Passes">Final pass plans of one guidance build.</param>
	/// <returns>One entry per unrecorded cell and side.</returns>
	private static List<HaulDeferredWork> BuildUnrecordedDeferred(Grid Grid, IReadOnlyList<LifecyclePlanner.PassPlan> Passes)
	{
		double CutBcyPerDepthM = Grid.AreaM2 * 1.30795061931439;
		double FillBcyPerDepthM = CutBcyPerDepthM * Grid.Compaction;
		List<HaulDeferredWork> Output = new List<HaulDeferredWork>();
		foreach (LifecyclePlanner.PassPlan PassPlan in Passes)
		{
			AppendShortDeferred(Output, HaulLaneBuilder.WorkKind.Cut, PassPlan.CutUnrecordedCells, CutBcyPerDepthM, "GUIDANCE_COVERAGE_OMITTED");
			AppendShortDeferred(Output, HaulLaneBuilder.WorkKind.Fill, PassPlan.FillUnrecordedCells, FillBcyPerDepthM, "GUIDANCE_COVERAGE_OMITTED");
		}
		return Output;
	}

	private static List<Pass> StripAllocatedCellsFromPasses(IReadOnlyList<Pass> Passes, IReadOnlyList<((int Bx, int By) Cell, double DepthM)> CutCells, IReadOnlyList<((int Bx, int By) Cell, double DepthM)> FillCells, Grid Grid, out List<Pass> OneSided)
	{
		Dictionary<(int, int), double> CutRemaining = AggregateDepthByCell(CutCells);
		Dictionary<(int, int), double> FillRemaining = AggregateDepthByCell(FillCells);
		double CutBcyPerDepthM = Grid.AreaM2 * 1.30795061931439;
		List<Pass> Output = new List<Pass>();
		OneSided = new List<Pass>();
		for (int Index = 0; Index < Passes.Count; Index++)
		{
			Pass Pass = Passes[Index];
			List<((int, int), double)> NextCut = SubtractDepths(Pass.CutCells, CutRemaining);
			List<((int, int), double)> NextFill = SubtractDepths(Pass.FillCells, FillRemaining);
			if (NextCut.Count == 0 && NextFill.Count == 0)
			{
				continue;
			}
			double LoadBcy = NextCut.Sum<((int, int), double)>((((int Bx, int By) Cell, double DepthM) Entry) => Entry.DepthM * CutBcyPerDepthM);
			if (NextCut.Count == 0 || NextFill.Count == 0)
			{
				(double, double) At = ((NextCut.Count > 0) ? Grid.CellCenterXy(NextCut[0].Item1.Item1, NextCut[0].Item1.Item2) : Grid.CellCenterXy(NextFill[0].Item1.Item1, NextFill[0].Item1.Item2));
				Pass Rebuilt = new Pass(NextCut, NextFill, LoadBcy, 0.0, At, At, At, At);
				CopyRouteIdentity(Pass, Rebuilt);
				if (Rebuilt.LastTouchedRoute <= 0)
				{
					Rebuilt.LastTouchedRoute = Index + 1;
				}
				OneSided.Add(Rebuilt);
			}
			else
			{
				Pass Rebuilt = HaulBuilder.Passes.BuildPass(Grid, NextCut, NextFill, LoadBcy, Obstacles.EMPTY_OBSTACLES, Ordered: true);
				CopyRouteIdentity(Pass, Rebuilt);
				Output.Add(Rebuilt);
			}
		}
		return Output;
	}

	/// <summary>
	/// Copies the labels a rebuilt route must keep so a later balance warning
	/// still names the stage, the source, and the route that last held the soil.
	/// </summary>
	/// <param name="From">Route before the cells were stripped.</param>
	/// <param name="To">Route built from the cells that stayed.</param>
	private static void CopyRouteIdentity(Pass From, Pass To)
	{
		To.CutHeadingDeg = From.CutHeadingDeg;
		To.FillHeadingDeg = From.FillHeadingDeg;
		To.Stage = From.Stage;
		To.RibbonOrder = From.RibbonOrder;
		To.StackedLifts = From.StackedLifts;
		To.Finishing = From.Finishing;
		To.SoilSource = From.SoilSource;
		To.LastTouchedRoute = From.LastTouchedRoute;
	}

	private static Dictionary<(int Bx, int By), double> AggregateDepthByCell(IReadOnlyList<((int Bx, int By) Cell, double DepthM)> Cells)
	{
		Dictionary<(int, int), double> Output = new Dictionary<(int, int), double>();
		foreach (var Entry in Cells)
		{
			if (!(Entry.DepthM <= 0.0))
			{
				Output.TryGetValue(Entry.Cell, out var Existing);
				Output[Entry.Cell] = Existing + Entry.DepthM;
			}
		}
		return Output;
	}

	private static List<((int Bx, int By) Cell, double DepthM)> SubtractDepths(IReadOnlyList<((int Bx, int By) Cell, double DepthM)> Cells, Dictionary<(int Bx, int By), double> Remaining)
	{
		List<((int, int), double)> Output = new List<((int, int), double)>();
		foreach (var Entry in Cells)
		{
			if (!Remaining.TryGetValue(Entry.Cell, out var RemoveM) || RemoveM <= 1E-09)
			{
				Output.Add(Entry);
				continue;
			}
			double KeepM = Entry.DepthM - RemoveM;
			if (KeepM > 1E-09)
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
	private static List<HaulDeferredWork> RelabelUnpairedMinimumLength(GuidancePlanner.BuildResult Plan, IReadOnlyList<HaulDeferredWork> Deferred)
	{
		HashSet<(HaulLaneBuilder.WorkKind, (int, int))> MinimumLength = new HashSet<(HaulLaneBuilder.WorkKind, (int, int))>();
		foreach (LifecyclePlanner.PassPlan PassPlan in Plan.Passes)
		{
			if (PassPlan.DeferredEntirePass)
			{
				continue;
			}
			foreach (var cutShortOmittedCell in PassPlan.CutShortOmittedCells)
			{
				MinimumLength.Add((HaulLaneBuilder.WorkKind.Cut, cutShortOmittedCell.Cell));
			}
			foreach (var fillShortOmittedCell in PassPlan.FillShortOmittedCells)
			{
				MinimumLength.Add((HaulLaneBuilder.WorkKind.Fill, fillShortOmittedCell.Cell));
			}
		}
		List<HaulDeferredWork> Output = new List<HaulDeferredWork>(Deferred.Count);
		foreach (HaulDeferredWork Entry in Deferred)
		{
			if (Entry.Reason == "GUIDANCE_SEQUENCE_FAILED" && MinimumLength.Contains((Entry.Kind, Entry.Cell)))
			{
				Output.Add(new HaulDeferredWork(Entry.Kind, Entry.Cell, Entry.LayerIndex, Entry.DepthM, Entry.VolumeBcy, "BELOW_MINIMUM_WORK_LENGTH"));
			}
			else
			{
				Output.Add(Entry);
			}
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
	/// branch already carries those cells in <paramref name="ExtraDeferred" />.
	/// </param>
	internal static void RecordGuidanceDeferredWork(HaulBuilderResult Result, Grid Grid, GuidancePlanner.BuildResult Plan, IReadOnlyList<HaulDeferredWork> ExtraDeferred, int CleanupCycleCount, bool AppendPlanShortLists = true)
	{
		double CutBcyPerDepthM = Grid.AreaM2 * 1.30795061931439;
		double FillBcyPerDepthM = CutBcyPerDepthM * Grid.Compaction;
		List<HaulDeferredWork> ShortDeferred = new List<HaulDeferredWork>();
		int SequenceFailedPasses = 0;
		foreach (LifecyclePlanner.PassPlan PassPlan in Plan.Passes)
		{
			string Reason = (PassPlan.DeferredEntirePass ? "GUIDANCE_SEQUENCE_FAILED" : "BELOW_MINIMUM_WORK_LENGTH");
			if (PassPlan.DeferredEntirePass)
			{
				SequenceFailedPasses++;
			}
			if (AppendPlanShortLists)
			{
				AppendShortDeferred(ShortDeferred, HaulLaneBuilder.WorkKind.Cut, PassPlan.CutShortOmittedCells, CutBcyPerDepthM, Reason);
				AppendShortDeferred(ShortDeferred, HaulLaneBuilder.WorkKind.Fill, PassPlan.FillShortOmittedCells, FillBcyPerDepthM, Reason);
			}
		}
		ShortDeferred.AddRange(ExtraDeferred);
		if (ShortDeferred.Count != 0)
		{
			List<HaulDeferredWork> Merged = new List<HaulDeferredWork>();
			if (Result.HaulOptimization != null)
			{
				Merged.AddRange(Result.HaulOptimization.DeferredWork);
			}
			Merged.AddRange(ShortDeferred);
			double DeferredCutBcy = Merged.Where((HaulDeferredWork Entry) => Entry.Kind == HaulLaneBuilder.WorkKind.Cut).Sum((HaulDeferredWork Entry) => Entry.VolumeBcy);
			double DeferredFillBcy = Merged.Where((HaulDeferredWork Entry) => Entry.Kind == HaulLaneBuilder.WorkKind.Fill).Sum((HaulDeferredWork Entry) => Entry.VolumeBcy);
			double RequiredCutBcy = Result.DeferredWorkSummary?.RequiredCutBcy ?? Result.HaulOptimization?.PassResult.Passes.Sum((Pass Pass) => Pass.LoadBcy) ?? DeferredCutBcy;
			double RequiredFillBcy = Result.DeferredWorkSummary?.RequiredFillBcy ?? RequiredCutBcy;
			if (Result.HaulOptimization != null)
			{
				HaulOptimizationResult Previous = Result.HaulOptimization;
				Result.HaulOptimization = new HaulOptimizationResult(Previous.PassResult, Previous.Axis, Previous.CutLaneCount, Previous.FillLaneCount, Previous.TotalAssignedBcy, DeferredCutBcy, DeferredFillBcy, Merged, Previous.Validation, Previous.PairRefinementSwaps, Previous.PairRefinementBeforeM, Previous.PairRefinementAfterM, Previous.CompactPreflightFailures, Previous.CompactOmittedCycles, Previous.EdgeCompletionCycles, Previous.EdgeOmittedCycles);
				Result.HaulOptimization.CopyClusterModeFrom(Previous);
			}
			Result.DeferredWorkSummary = HaulDeferredWorkSummary.Create(RequiredCutBcy, RequiredFillBcy, DeferredCutBcy, DeferredFillBcy, Merged);
			double ShortCutBcy = ShortDeferred.Where((HaulDeferredWork Entry) => Entry.Kind == HaulLaneBuilder.WorkKind.Cut).Sum((HaulDeferredWork Entry) => Entry.VolumeBcy);
			double ShortFillBcy = ShortDeferred.Where((HaulDeferredWork Entry) => Entry.Kind == HaulLaneBuilder.WorkKind.Fill).Sum((HaulDeferredWork Entry) => Entry.VolumeBcy);
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Deferred {0} guidance cell(s) after cleanup routing ({1:F3} BCY cut, {2:F3} BCY fill; {3} unsequenceable pass(es); {4} cleanup route(s)).", ShortDeferred.Count, ShortCutBcy, ShortFillBcy, SequenceFailedPasses, CleanupCycleCount));
		}
	}

	private static void AppendShortDeferred(List<HaulDeferredWork> Output, HaulLaneBuilder.WorkKind Kind, IReadOnlyList<((int Bx, int By) Cell, double DepthM)> Cells, double BcyPerDepthM, string Reason)
	{
		for (int Index = 0; Index < Cells.Count; Index++)
		{
			((int, int), double) Entry = Cells[Index];
			if (!(Entry.Item2 <= 0.0))
			{
				Output.Add(new HaulDeferredWork(Kind, Entry.Item1, Index, Entry.Item2, Entry.Item2 * BcyPerDepthM, Reason));
			}
		}
	}

	/// <summary>
	/// Builds one cut/fill guidance PNG for each of the first N routes.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void BuildRouteGuidanceImages(HaulBuilderResult Result, Grid Grid, HaulBuilderOptions Options)
	{
		if (Options.RouteGuidanceImageCount <= 0 || Result.LifecycleGuidance == null)
		{
			return;
		}
		int PassCount = Result.Route?.OrderedPasses.Count ?? 0;
		if (PassCount > 0)
		{
			// A later guidance pass can publish fewer routes. Drop the old pair sheets first.
			List<String> StalePairs = new List<String>();
			foreach (String Key in Result.PngBytesByName.Keys)
			{
				if (Key.StartsWith("pair_", StringComparison.Ordinal))
				{
					StalePairs.Add(Key);
				}
			}

			foreach (String Key in StalePairs)
			{
				Result.PngBytesByName.Remove(Key);
			}

			int Take = Math.Min(Options.RouteGuidanceImageCount, PassCount);
			double BladeM = Options.BladeWidthMm / 1000.0;
			List<Pass> Passes = Result.Route.OrderedPasses;
			for (int RouteNumber = 1; RouteNumber <= Take; RouteNumber++)
			{
				string Key = string.Format(CultureInfo.InvariantCulture, "pair_{0:D4}", RouteNumber);
				double[,] Ground = RouteSheetGround.Before(Grid, Passes, RouteNumber);
				Result.PngBytesByName[Key] = Render.RenderConsecutiveRouteSequencePng(Result.LifecycleGuidance, Grid, RouteNumber, 1, BladeM, 24, 8, Ground);
			}
		}
	}

	/// <summary>
	/// Builds random PNGs of three consecutive routes with red cut and blue fill.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void BuildRouteTriplets(HaulBuilderResult Result, Grid Grid, HaulBuilderOptions Options)
	{
		if (Options.RandomRouteTripletCount <= 0 || Result.LifecycleGuidance == null)
		{
			return;
		}
		int PassCount = Result.Route?.OrderedPasses.Count ?? 0;
		if (PassCount < 3)
		{
			return;
		}
		int MaximumStart = PassCount - 3 + 1;
		int Take = Math.Min(Options.RandomRouteTripletCount, MaximumStart);
		Random Rng = new Random(Options.RandomSeed);
		HashSet<int> Starts = new HashSet<int>();
		while (Starts.Count < Take)
		{
			Starts.Add(Rng.Next(1, MaximumStart + 1));
		}
		double BladeM = Options.BladeWidthMm / 1000.0;
		List<Pass> Passes = Result.Route.OrderedPasses;
		foreach (int Start in Starts.OrderBy((int Value) => Value))
		{
			int End = Start + 3 - 1;
			string Key = string.Format(CultureInfo.InvariantCulture, "triplet_{0:D4}_{1:D4}", Start, End);
			double[,] Ground = RouteSheetGround.Before(Grid, Passes, Start);
			Result.PngBytesByName[Key] = Render.RenderConsecutiveRouteSequencePng(Result.LifecycleGuidance, Grid, Start, 3, BladeM, 24, 8, Ground);
		}
	}

	/// <summary>
	/// Calculates pivot extra haul m.
	/// </summary>
	/// <param name="Route">The route used by the operation.</param>
	/// <param name="StaticObstacles">The static obstacles used by the operation.</param>
	/// <param name="ArmObstacles">The arm obstacles used by the operation.</param>
	/// <returns>The resulting pivot extra haul m.</returns>
	private static double CalculatePivotExtraHaulM(Route Route, ObstacleField StaticObstacles, IReadOnlyDictionary<int, ObstacleField> ArmObstacles)
	{
		double ExtraM = 0.0;
		for (int Index = 0; Index < Route.OrderedPasses.Count; Index++)
		{
			int RouteNumber = Index + 1;
			if (ArmObstacles.TryGetValue(RouteNumber, out ObstacleField Field) && Field != null)
			{
				Pass Pass = Route.OrderedPasses[Index];
				double CombinedM = Field.PathLength(Pass.CutEndXy, Pass.FillStartXy);
				double StaticM = (StaticObstacles.Active ? StaticObstacles.PathLength(Pass.CutEndXy, Pass.FillStartXy) : SegmentDistance(Pass.CutEndXy, Pass.FillStartXy));
				ExtraM += Math.Max(0.0, CombinedM - StaticM);
			}
		}
		return ExtraM;
	}

	private static double SegmentDistance((double X, double Y) First, (double X, double Y) Second)
	{
		double num = Second.X - First.X;
		double Dy = Second.Y - First.Y;
		return Math.Sqrt(num * num + Dy * Dy);
	}

	/// <summary>
	/// Builds pair samples.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Points">The points used by the operation.</param>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void BuildPairSamples(HaulBuilderResult Result, Grid Grid, IReadOnlyList<GuidancePoint> Points, HaulBuilderOptions Options)
	{
		if (Options.RandomRouteImageCount <= 0)
		{
			return;
		}
		Dictionary<int, List<GuidancePoint>> ByPass = new Dictionary<int, List<GuidancePoint>>();
		for (int Iter3 = 0; Iter3 < Points.Count; Iter3++)
		{
			GuidancePoint Point2 = Points[Iter3];
			if (!ByPass.TryGetValue(Point2.PassNo, out var Bucket))
			{
				Bucket = new List<GuidancePoint>();
				ByPass[Point2.PassNo] = Bucket;
			}
			Bucket.Add(Point2);
		}
		List<int> Usable = new List<int>();
		foreach (KeyValuePair<int, List<GuidancePoint>> Entry in ByPass)
		{
			bool num = Entry.Value.Any((GuidancePoint Point) => Point.Action == "CUT");
			bool HasFill = Entry.Value.Any((GuidancePoint Point) => Point.Action == "FILL");
			if (num && HasFill)
			{
				Usable.Add(Entry.Key);
			}
		}
		if (Usable.Count > 0)
		{
			int Take = Math.Min(Options.RandomRouteImageCount, Usable.Count);
			Random Rng = new Random(Options.RandomSeed);
			List<int> Pool = new List<int>(Usable);
			for (int Iter2 = 0; Iter2 < Pool.Count; Iter2++)
			{
				int Swap = Iter2 + Rng.Next(Pool.Count - Iter2);
				List<int> list = Pool;
				int index = Iter2;
				int index2 = Swap;
				int value = Pool[Swap];
				int value2 = Pool[Iter2];
				list[index] = value;
				Pool[index2] = value2;
			}
			List<int> Chosen = (from Value in Pool.Take(Take)
				orderby Value
				select Value).ToList();
			double BladeM = Options.BladeWidthMm / 1000.0;
			for (int Iter = 0; Iter < Chosen.Count; Iter++)
			{
				int PassNo = Chosen[Iter];
				string Key = string.Format(CultureInfo.InvariantCulture, "pair_{0:D4}", PassNo);
				Result.PngBytesByName[Key] = Render.RenderSinglePairPng(Grid, ByPass[PassNo], BladeM);
			}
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
	private static void BuildTimingAndMetrics(HaulBuilderResult Result, Grid Grid, PassResult PassResult, Route Route, double HeadingDeg, HaulBuilderOptions Options)
	{
		TimeParams Params = new TimeParams(Options.CutSpeedMph, Options.LoadedTravelSpeedMph, Options.FillSpeedMph, Options.UnloadedTravelSpeedMph, Options.AccelerationTimeS, Options.DecelerationTimeS, Options.FieldEfficiency);
		TimeResult Time = (Result.TimeResult = Timemodel.EstimateTime(Grid, Route, Params));
		double MovedBcy = 0.0;
		for (int Iter = 0; Iter < PassResult.Passes.Count; Iter++)
		{
			Pass Pass = PassResult.Passes[Iter];
			MovedBcy += Pass.LoadBcy;
		}
		int Valid = 0;
		for (int By = 0; By < Grid.Height; By++)
		{
			for (int Bx = 0; Bx < Grid.Width; Bx++)
			{
				if (Grid.Valid[By, Bx])
				{
					Valid++;
				}
			}
		}
		double AreaAc = (double)Valid * Grid.AreaM2 / 4046.8564224;
		double DeterministicH = ((Result.DetailedGuidanceTime != null) ? ((Result.DetailedGuidanceTime.MotionSeconds + Result.DetailedGuidanceTime.EventSeconds) / 3600.0) : ((Time.TotalTimeS - Time.OtherTimeS) / 3600.0));
		double ScheduledH = ((Result.DetailedGuidanceTime != null) ? (Result.DetailedGuidanceTime.TotalSeconds / 3600.0) : (Time.TotalTimeS / 3600.0));
		double DeterministicMoveRate = ((DeterministicH > 0.0) ? (MovedBcy / DeterministicH) : 0.0);
		double ScheduledMoveRate = ((ScheduledH > 0.0) ? (MovedBcy / ScheduledH) : 0.0);
		double GoldenAchievementPercent = 100.0 * DeterministicMoveRate / 200.0;
		double AvgMoveYd = ((PassResult.Passes.Count > 0) ? (Time.HaulingDistM / (double)PassResult.Passes.Count / 0.9144) : 0.0);
		Result.Metrics = new HaulAnalysisMetrics
		{
			ValidAreas = Valid,
			FieldAreaAcres = AreaAc,
			MoveVolumeBcy = MovedBcy,
			DeterministicHours = DeterministicH,
			ScheduledHours = ScheduledH,
			DeterministicMoveRateBcyPerHour = DeterministicMoveRate,
			ScheduledMoveRateBcyPerHour = ScheduledMoveRate,
			MoveVolumeBcyPerAcre = ((AreaAc > 0.0) ? (MovedBcy / AreaAc) : 0.0),
			GoldenMoveRateTargetBcyPerHour = 200.0,
			GoldenMoveRateAchievementPercent = GoldenAchievementPercent,
			MeetsGoldenMoveRateTarget = (DeterministicMoveRate >= 200.0),
			AreaRateAcresPerHour = ((ScheduledH > 0.0) ? (AreaAc / ScheduledH) : 0.0),
			AverageMoveDistanceYards = AvgMoveYd,
			LaneAxisHeadingDeg = HeadingDeg,
			PivotExtraHaulM = Result.PivotExtraHaulM,
			PivotAddedTimeS = Result.PivotAddedTimeS,
			ManualCleanupBcy = (Result.DeferredWorkSummary?.ManualCleanupBcy ?? 0.0),
			DeferredCutBcy = (Result.DeferredWorkSummary?.DeferredCutBcy ?? PassResult.UnmatchedCutBcy),
			DeferredFillBcy = (Result.DeferredWorkSummary?.DeferredFillBcy ?? PassResult.UnmatchedFillBcy)
		};
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Productivity: {0:F1} BCY/deterministic guidance hour versus {1:F1} golden target ({2:F1}%); scheduled productivity={3:F1} BCY/h; automatic volume={4:F1} BCY/acre.", DeterministicMoveRate, 200.0, GoldenAchievementPercent, ScheduledMoveRate, Result.Metrics.MoveVolumeBcyPerAcre));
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
	private static void AttachDieselEstimate(HaulBuilderResult Result, Grid? Grid, PassResult PassResult, HaulBuilderOptions Options)
	{
		if (Options.Diesel == null || !DieselCost.RequestsEstimate(Options.Diesel))
		{
			return;
		}
		DieselCost.PhaseHours Hours = ((Result.DetailedGuidanceTime != null) ? DieselCost.HoursFromGuidance(Result.DetailedGuidanceTime.PhaseSeconds) : DieselCost.HoursFromTimeModel(Result.TimeResult));
		DieselOptions Diesel = Options.Diesel;
		List<DieselCost.Cycle> Cycles = new List<DieselCost.Cycle>();
		DieselCost.Cycle Average = BuildAverageDieselCycle(Diesel, Result.TimeResult, PassResult, Grid);
		if (Average != null)
		{
			Cycles.Add(Average);
		}
		DieselCost.Result Priced = (Result.DieselEstimate = DieselCost.Estimate(new DieselCost.Request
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
			Cycles = Cycles
		}));
		if (Priced.Blocked)
		{
			for (int Index = 0; Index < Priced.Warnings.Count; Index++)
			{
				Result.Messages.Add("Diesel: " + Priced.Warnings[Index]);
			}
			return;
		}
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Diesel: {0:F1} gal, {1:F1} gal/h ({2:F0}% of max), ${3:F2}.", Priced.TotalGallons, Priced.AverageFuelGalPerHour, Priced.AverageLoadPercent, Priced.TotalCost));
		Result.Messages.Add("Diesel assumptions: " + string.Join("; ", Priced.Assumptions));
		for (int Index2 = 0; Index2 < Priced.Warnings.Count; Index2++)
		{
			Result.Messages.Add("Diesel: " + Priced.Warnings[Index2]);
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
	private static DieselCost.Cycle? BuildAverageDieselCycle(DieselOptions Diesel, TimeResult? Time, PassResult PassResult, Grid? Grid)
	{
		if (!Diesel.EmptyRigWeightLb.HasValue || Time == null)
		{
			return null;
		}
		double VolumeSum = 0.0;
		int VolumeCount = 0;
		for (int Index = 0; Index < PassResult.Passes.Count; Index++)
		{
			double LoadBcy = PassResult.Passes[Index].LoadBcy;
			if (double.IsFinite(LoadBcy) && !(LoadBcy < 0.0))
			{
				VolumeSum += LoadBcy;
				VolumeCount++;
			}
		}
		if (VolumeCount == 0)
		{
			return null;
		}
		double? Grade = ((Grid == null) ? null : MeanHaulGrade(Grid, PassResult));
		return DieselCost.AverageCycle(Time.HaulingDistM / 0.3048, Time.HaulingTimeS / 3600.0, Time.ReturningDistM / 0.3048, Time.ReturningTimeS / 3600.0, VolumeSum / (double)VolumeCount, Grade);
	}

	/// <summary>
	/// Distance-weighted rise over run from cut cells to fill cells.
	/// </summary>
	/// <param name="Grid">Existing ground elevations in metres.</param>
	/// <param name="PassResult">Cycles with a haul length and cell lists.</param>
	/// <returns>The grade, or null when no cycle has both ends.</returns>
	private static double? MeanHaulGrade(Grid Grid, PassResult PassResult)
	{
		double Weighted = 0.0;
		double Weight = 0.0;
		for (int Index = 0; Index < PassResult.Passes.Count; Index++)
		{
			Pass Pass = PassResult.Passes[Index];
			if (!(Pass.HaulDistanceM <= 0.0) && TryMeanElevationM(Grid, Pass.CutCells, out var CutM) && TryMeanElevationM(Grid, Pass.FillCells, out var FillM))
			{
				double Grade = (FillM - CutM) / Pass.HaulDistanceM;
				Weighted += Grade * Pass.HaulDistanceM;
				Weight += Pass.HaulDistanceM;
			}
		}
		if (Weight <= 0.0)
		{
			return null;
		}
		return Weighted / Weight;
	}

	private static bool TryMeanElevationM(Grid Grid, List<((int Bx, int By) Cell, double DepthM)> Cells, out double MeanM)
	{
		double Sum = 0.0;
		int Count = 0;
		for (int Index = 0; Index < Cells.Count; Index++)
		{
			(int, int) Cell = Cells[Index].Cell;
			if (Cell.Item2 >= 0 && Cell.Item1 >= 0 && Cell.Item2 < Grid.Height && Cell.Item1 < Grid.Width)
			{
				double ElevationM = Grid.Existing[Cell.Item2, Cell.Item1];
				if (double.IsFinite(ElevationM))
				{
					Sum += ElevationM;
					Count++;
				}
			}
		}
		if (Count == 0)
		{
			MeanM = 0.0;
			return false;
		}
		MeanM = Sum / (double)Count;
		return true;
	}

	/// <summary>
	/// Builds animations.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Route">The route used by the operation.</param>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void BuildAnimations(HaulBuilderResult Result, Grid Grid, Route Route, HaulBuilderOptions Options)
	{
		if (!Options.IncludeAnimationGif && !Options.IncludeAnimationFrames)
		{
			return;
		}
		Animate.AnimationPayload Payload = Animate.AnimateLeveling(Grid, Route.OrderedPasses, Options.AnimationStride, Options.AnimationPixelsPerCell, 80, Options.AnimationMode);
		if (Options.IncludeAnimationGif && Payload.GifBytes != null)
		{
			Result.AnimationGifBytes = Payload.GifBytes;
		}
		if (Options.IncludeAnimationFrames)
		{
			for (int Iter = 0; Iter < Payload.FramePngBytes.Count; Iter++)
			{
				Result.PngBytesByName[string.Format(CultureInfo.InvariantCulture, "animation_frame_{0:D5}", Iter)] = Payload.FramePngBytes[Iter];
			}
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
	private static void BuildPivot(HaulBuilderResult Result, Grid Grid, Route Route, ObstacleField Obstacles, HaulBuilderOptions Options)
	{
		if (!Options.EnablePivot)
		{
			return;
		}
		Pivot.Grid PivotGrid = ToPivotGrid(Grid);
		List<Pivot.Pass> PivotPasses = ToPivotPasses(Route.OrderedPasses);
		Pivot.ObstacleField PivotObstacles = ToPivotObstacleField(Obstacles);
		(double, double)? PivotCenter = ResolvePivotCenter(Result, Grid, Options.PivotCenter);
		Pivot.PivotGeometry Geometry = Pivot.ComputePivotGeometry(PivotGrid, Options.PivotWheelbaseFt, Options.PivotClearanceFt, PivotCenter);
		Pivot.PivotPlan Plan = Pivot.PlanPivot(PivotGrid, PivotPasses, Geometry, 720, Options.PivotMoveCost);
		Dictionary<int, Pivot.ObstacleField> Arm = Pivot.BuildArmObstacles(Geometry, Plan, PivotObstacles, Options.EquipmentWidthFt * 0.3048 / 2.0);
		(int Routed, double ExtraHaulM, int UnderArm, List<int> RoutedPasses) tuple = Pivot.PivotDetourStats(PivotPasses, Arm);
		int Routed = tuple.Routed;
		double ExtraHaulM = tuple.ExtraHaulM;
		int UnderArm = tuple.UnderArm;
		Result.PivotGeometry = Geometry;
		Result.PivotPlan = Plan;
		Result.ArmObstacles = Arm;
		Result.PivotExtraHaulM = ExtraHaulM;
		Result.PivotCsvData = Pivot.WritePivotCsv(Plan);
		Result.CsvTextByName["pivot"] = BuildPivotCsv(Result.PivotCsvData);
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Pivot schedule selected {0} position(s), {1} move(s), {2} loaded-haul detour candidate(s), and {3} work-under-arm conflict(s).", Plan.Positions.Count, Plan.MoveCount, Routed, UnderArm));
		string PivotDir = Path.Combine(Path.GetTempPath(), "haulbuilder_pivot_png_" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(PivotDir);
		try
		{
			foreach (string PathItem in Pivot.RenderPivotPngs(PivotGrid, PivotPasses, Plan, PivotDir, Options.PivotMode, Options.PivotPixelsPerCell))
			{
				string Name = Path.GetFileNameWithoutExtension(PathItem);
				Result.PivotPngBytesByName[Name] = File.ReadAllBytes(PathItem);
			}
		}
		finally
		{
			try
			{
				Directory.Delete(PivotDir, recursive: true);
			}
			catch (IOException)
			{
			}
			catch (UnauthorizedAccessException)
			{
			}
		}
		if (!Options.IncludePivotAnimationGif && !Options.IncludePivotAnimationFrames)
		{
			return;
		}
		Animate.AnimationPayload Payload = Animate.AnimatePivotLeveling(Grid, Route.OrderedPasses, Plan, Options.PivotAnimationStride, Options.PivotPixelsPerCell, Options.PivotMode);
		if (Options.IncludePivotAnimationGif)
		{
			Result.PivotAnimationGifBytes = Payload.GifBytes;
		}
		if (Options.IncludePivotAnimationFrames)
		{
			for (int Iter = 0; Iter < Payload.FramePngBytes.Count; Iter++)
			{
				Result.PivotPngBytesByName[string.Format(CultureInfo.InvariantCulture, "pivot_animation_frame_{0:D5}", Iter)] = Payload.FramePngBytes[Iter];
			}
		}
	}

	/// <summary>
	/// Executes the to pivot grid operation.
	/// </summary>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <returns>The resulting to pivot grid.</returns>
	private static Pivot.Grid ToPivotGrid(Grid Grid)
	{
		return new Pivot.Grid(Grid.GridSizeM, Grid.MinX, Grid.MinY, Grid.Zone, Grid.IsNorthern, Grid.Existing, Grid.Target, Grid.Valid);
	}

	/// <summary>
	/// Resolves pivot center.
	/// </summary>
	/// <param name="Result">The result used by the operation.</param>
	/// <param name="Grid">Field grid used by the operation.</param>
	/// <param name="Specification">The specification used by the operation.</param>
	/// <returns>The resulting pivot center.</returns>
	private static (double X, double Y)? ResolvePivotCenter(HaulBuilderResult Result, Grid Grid, string? Specification)
	{
		if (string.IsNullOrWhiteSpace(Specification))
		{
			return null;
		}
		string[] Parts = Specification.Split(',');
		if (Parts.Length != 2 || !double.TryParse(Parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var Lat) || !double.TryParse(Parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var Lon))
		{
			throw new ArgumentException("PivotCenter must be formatted as lat,lon.", "Specification");
		}
		UtmCoord Center = Agd.UtmFromLatlon(Lat, Lon);
		if (Center.Zone != Grid.Zone || Center.IsNorthern != Grid.IsNorthern)
		{
			Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Pivot center projects to UTM zone {0}{1}, while the field uses {2}{3}; continuing with projected coordinates.", Center.Zone, Center.IsNorthern ? "N" : "S", Grid.Zone, Grid.IsNorthern ? "N" : "S"));
		}
		return (Center.Easting, Center.Northing);
	}

	/// <summary>
	/// Executes the to pivot passes operation.
	/// </summary>
	/// <param name="Passes">The passes used by the operation.</param>
	/// <returns>The resulting to pivot passes.</returns>
	private static List<Pivot.Pass> ToPivotPasses(IReadOnlyList<Pass> Passes)
	{
		List<Pivot.Pass> Out = new List<Pivot.Pass>();
		for (int Iter = 0; Iter < Passes.Count; Iter++)
		{
			List<Pivot.PassCell> Cut = new List<Pivot.PassCell>();
			foreach (var Entry2 in Passes[Iter].CutCells)
			{
				Cut.Add(new Pivot.PassCell(Entry2.Cell.Bx, Entry2.Cell.By, Entry2.DepthM));
			}
			List<Pivot.PassCell> Fill = new List<Pivot.PassCell>();
			foreach (var Entry in Passes[Iter].FillCells)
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
	private static Pivot.ObstacleField ToPivotObstacleField(ObstacleField Obstacles)
	{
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
	private static Dictionary<int, ObstacleField>? ToGuidanceObstacleFields(Dictionary<int, Pivot.ObstacleField>? Obstacles)
	{
		if (Obstacles == null || Obstacles.Count == 0)
		{
			return null;
		}
		Dictionary<Pivot.ObstacleField, ObstacleField> Cache = new Dictionary<Pivot.ObstacleField, ObstacleField>();
		Dictionary<int, ObstacleField> Result = new Dictionary<int, ObstacleField>();
		foreach (KeyValuePair<int, Pivot.ObstacleField> Entry in Obstacles)
		{
			if (!Cache.TryGetValue(Entry.Value, out var Field))
			{
				List<ExclusionZone> Zones = new List<ExclusionZone>();
				foreach (Pivot.ExclusionZone Zone in Entry.Value.Zones)
				{
					List<(double, double)> Ring = new List<(double, double)>(Zone.Ring);
					List<(double, double)> BufferRing = new List<(double, double)>(Zone.BufferRing);
					Zones.Add(new ExclusionZone(Ring, BufferRing, Zone.BBox));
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
	private static List<List<(double Lat, double Lon)>> ParsePolygonSpecs(IReadOnlyList<string> Specs)
	{
		List<List<(double, double)>> Rings = new List<List<(double, double)>>();
		for (int Iter = 0; Iter < Specs.Count; Iter++)
		{
			string text = Specs[Iter];
			List<(double, double)> Ring = new List<(double, double)>();
			string[] Chunks = text.Replace("\n", ";", StringComparison.Ordinal).Split(';', StringSplitOptions.RemoveEmptyEntries);
			for (int C = 0; C < Chunks.Length; C++)
			{
				string[] Parts = Chunks[C].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
				if (Parts.Length != 2)
				{
					throw new ArgumentException("Invalid exclusion vertex '" + Chunks[C] + "'. Expected 'lat,lon'.");
				}
				Ring.Add((double.Parse(Parts[0], CultureInfo.InvariantCulture), double.Parse(Parts[1], CultureInfo.InvariantCulture)));
			}
			if (Ring.Count < 3)
			{
				throw new ArgumentException("Exclusion polygon needs at least 3 vertices.");
			}
			Rings.Add(Ring);
		}
		return Rings;
	}

	/// <summary>
	/// Builds zone csv.
	/// </summary>
	/// <param name="Steps">The steps used by the operation.</param>
	/// <returns>The resulting zone csv.</returns>
	private static string BuildZoneCsv(IReadOnlyList<ZoneStep> Steps)
	{
		StringBuilder Sb = new StringBuilder();
		Sb.AppendLine("work_order,zone_id,compass,loads,moved_bcy,easting_m,northing_m,lat,lon,first_pass,last_pass,mean_pass");
		for (int Iter = 0; Iter < Steps.Count; Iter++)
		{
			dynamic S = Steps[Iter];
			Sb.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4:F1},{5:F2},{6:F2},{7:F7},{8:F7},{9},{10},{11:F0}", (int)S.WorkOrder, (int)S.ZoneId, (string)S.Compass, (int)S.NLoads, (double)S.TotalBcy, (double)S.Easting, (double)S.Northing, (double)S.Lat, (double)S.Lon, (int)S.FirstPass, (int)S.LastPass, (double)S.MeanPass);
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
	private static string BuildPairsCsv(IReadOnlyList<CutFillPair> Pairs, AgdField Field)
	{
		StringBuilder Sb = new StringBuilder();
		Sb.AppendLine("order,load_bcy,haul_m,total_cut_bcy_before,total_fill_bcy_before,route_time_s,cut_start_lat,cut_start_lon,cut_end_lat,cut_end_lon,fill_start_lat,fill_start_lon,fill_end_lat,fill_end_lon");
		for (int Iter = 0; Iter < Pairs.Count; Iter++)
		{
			CutFillPair P = Pairs[Iter];
			var (CsLat, CsLon) = Agd.LatLonFromUtm(P.CutStartXy.X, P.CutStartXy.Y, Field.Zone, Field.IsNorthern);
			var (CeLat, CeLon) = Agd.LatLonFromUtm(P.CutEndXy.X, P.CutEndXy.Y, Field.Zone, Field.IsNorthern);
			var (FsLat, FsLon) = Agd.LatLonFromUtm(P.FillStartXy.X, P.FillStartXy.Y, Field.Zone, Field.IsNorthern);
			var (FeLat, FeLon) = Agd.LatLonFromUtm(P.FillEndXy.X, P.FillEndXy.Y, Field.Zone, Field.IsNorthern);
			Sb.AppendFormat(CultureInfo.InvariantCulture, "{0},{1:F2},{2:F1},{3:F2},{4:F2},{5:F1},{6:F7},{7:F7},{8:F7},{9:F7},{10:F7},{11:F7},{12:F7},{13:F7}", P.Order, P.LoadBcy, P.HaulDistanceM, P.TotalCutBcyBefore, P.TotalFillBcyBefore, P.RouteTimeS, CsLat, CsLon, CeLat, CeLon, FsLat, FsLon, FeLat, FeLon);
			Sb.AppendLine();
		}
		return Sb.ToString();
	}

	/// <summary>
	/// Builds guidance csv.
	/// </summary>
	/// <param name="Points">The points used by the operation.</param>
	/// <returns>The resulting guidance csv.</returns>
	private static string BuildGuidanceCsv(IReadOnlyList<GuidancePoint> Points)
	{
		StringBuilder Sb = new StringBuilder();
		Sb.AppendLine("seq,pass_no,action,x,y,lat,lon,depth_mm,heading_deg,blade,instruction");
		for (int Iter = 0; Iter < Points.Count; Iter++)
		{
			dynamic P = Points[Iter];
			Sb.AppendFormat(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F3},{4:F3},{5:F7},{6:F7},{7:F1},{8:F1},{9},{10}", (int)P.Seq, (int)P.PassNo, (string)P.Action, (double)P.X, (double)P.Y, (double)P.Lat, (double)P.Lon, (double)P.DepthMm, (double)P.HeadingDeg, (string)P.Blade, (string)P.Instruction);
			Sb.AppendLine();
		}
		return Sb.ToString();
	}

	/// <summary>
	/// Builds pivot csv.
	/// </summary>
	/// <param name="Data">The data used by the operation.</param>
	/// <returns>The resulting pivot csv.</returns>
	private static string BuildPivotCsv(Pivot.PivotCsvData Data)
	{
		StringBuilder Sb = new StringBuilder();
		foreach (KeyValuePair<string, string> Pair in Data.Metadata)
		{
			Sb.Append('#');
			Sb.Append(Pair.Key);
			Sb.Append('=');
			Sb.AppendLine(Pair.Value);
		}
		Sb.AppendLine("position,first_pass,last_pass,pass_count,bearing_deg,cardinal,move_deg,tip_lat,tip_lon,conflict_count");
		for (int Iter = 0; Iter < Data.Rows.Count; Iter++)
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
	private static RoadPadSurface? BeginRoads(HaulBuilderResult Result, Grid Grid, AgdField Field, HaulBuilderOptions Opt)
	{
		if (Opt.Roads.Count == 0 && Opt.WellPads.Count == 0)
		{
			return null;
		}
		List<(double, double)> Boundary = null;
		if (Field.Boundary.Count >= 3)
		{
			Boundary = GridMath.OrderBoundaryRing(Field.Boundary);
		}
		RoadPadSurface Surface = (Result.RoadPads = RoadPadBuild.Prepare(Grid, Opt, Boundary));
		foreach (string Warning in Surface.Warnings)
		{
			Result.Messages.Add(Warning.StartsWith("WARNING:", StringComparison.Ordinal) ? Warning : ("WARNING: " + Warning));
		}
		if (!Surface.RoadTopOk)
		{
			throw new InvalidOperationException((Surface.RoadTopFailure.Length > 0) ? Surface.RoadTopFailure : "Road top does not sit on the final field design.");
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
	/// <param name="RoadPasses">Road and pad trips in the same order as <see cref="P:HaulBuilder.RoadPadSurface.RoadCourses" />.</param>
	internal static void PublishRoadGuidance(HaulBuilderResult Result, Grid Grid, RoadPadSurface Surface, HaulBuilderOptions Opt, IReadOnlyList<Pass> RoadPasses)
	{
		if (Surface.RoadCourses.Count == 0 && Surface.RoadStageHours <= 0.0 && Surface.BladeShapingHours <= 0.0)
		{
			return;
		}
		int FirstIndex = FirstRoadPassIndex(Result, RoadPasses);
		List<GuidancePoint> Added = BuildRoadGuidancePoints(Result, Grid, Surface, RoadPasses, FirstIndex);
		if (Added.Count > 0)
		{
			if (Result.Guidance != null)
			{
				Result.Guidance.Points.AddRange(Added);
				int PassCount = Result.Guidance.NPasses;
				for (int Index = 0; Index < Added.Count; Index++)
				{
					if (Added[Index].PassNo > PassCount)
					{
						PassCount = Added[Index].PassNo;
					}
				}
				Result.Guidance.NPasses = PassCount;
			}
			if (Result.Guidance == null || Result.Guidance.Points != Result.GuidancePoints)
			{
				Result.GuidancePoints.AddRange(Added);
			}
			if (Opt.IncludeGuidanceCsv)
			{
				Result.CsvTextByName["guidance"] = BuildGuidanceCsv(Result.GuidancePoints);
			}
			if (Opt.IncludeGuidancePng)
			{
				Result.PngBytesByName["guidance"] = Render.RenderGuidancePng(Grid, Result.GuidancePoints, Opt.PixelsPerCell, Opt.BladeWidthMm / 1000.0, Result.Route?.OrderedPasses);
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
	private static List<GuidancePoint> BuildRoadGuidancePoints(HaulBuilderResult Result, Grid Grid, RoadPadSurface Surface, IReadOnlyList<Pass> RoadPasses, int FirstIndex)
	{
		List<GuidancePoint> Added = new List<GuidancePoint>();
		int Sequence = Result.GuidancePoints.Count;
		double CumulativeM = 0.0;
		if (Result.GuidancePoints.Count > 0)
		{
			CumulativeM = Result.GuidancePoints[Result.GuidancePoints.Count - 1].CumDistM;
		}
		if (Result.Guidance != null && Result.Guidance.Points.Count > Sequence)
		{
			Sequence = Result.Guidance.Points.Count;
			CumulativeM = Result.Guidance.Points[Result.Guidance.Points.Count - 1].CumDistM;
		}
		for (int TripIndex = 0; TripIndex < Surface.RoadCourses.Count; TripIndex++)
		{
			TripGuidance.TripCourse tripCourse = Surface.RoadCourses[TripIndex];
			Pass Trip = ((TripIndex < RoadPasses.Count) ? RoadPasses[TripIndex] : null);
			int PassNo = FirstIndex + TripIndex + 1;
			double CutDepthMm = ((Trip == null) ? 0.0 : MeanDepthMm(Trip.CutCells));
			double FillDepthMm = ((Trip == null) ? 0.0 : MeanDepthMm(Trip.FillCells));
			bool Started = false;
			double PreviousX = 0.0;
			double PreviousY = 0.0;
			foreach (TripGuidance.GuidancePoint Sample in tripCourse.Points)
			{
				double SegmentM = 0.0;
				if (Started)
				{
					double num = Sample.X - PreviousX;
					double Dy = Sample.Y - PreviousY;
					SegmentM = Math.Sqrt(num * num + Dy * Dy);
					CumulativeM += SegmentM;
				}
				Started = true;
				PreviousX = Sample.X;
				PreviousY = Sample.Y;
				Sequence++;
				string Action = RoadActionName(Sample.Action);
				double DepthMm = 0.0;
				if (Sample.Action == TripGuidance.GuidanceAction.Cut)
				{
					DepthMm = CutDepthMm;
				}
				else if (Sample.Action == TripGuidance.GuidanceAction.Fill)
				{
					DepthMm = FillDepthMm;
				}
				(double, double) LatLon = Agd.LatLonFromUtm(Sample.X, Sample.Y, Grid.Zone, Grid.IsNorthern);
				Added.Add(new GuidancePoint(Sequence, PassNo, Action, Sample.BladeDown ? "DOWN" : "UP", Sample.X, Sample.Y, LatLon.Item1, LatLon.Item2, DepthMm, BearingFromEastRad(Sample.HeadingRad), SegmentM, CumulativeM, RoadGuidanceInstruction(Action, DepthMm)));
			}
		}
		return Added;
	}

	/// <summary>
	/// Adds the road and pad stage onto the guidance clock the published hours use.
	/// </summary>
	/// <param name="Result">Run whose <see cref="P:HaulBuilder.HaulBuilderResult.DetailedGuidanceTime" /> is replaced.</param>
	/// <param name="Surface">Stage hours and courses. The hours already include field efficiency.</param>
	/// <param name="Opt">Field efficiency, used to split productive time from the allowance.</param>
	/// <param name="FirstIndex">Zero-based index of the first road trip in the published route.</param>
	private static void AddRoadStageToGuidanceClock(HaulBuilderResult Result, RoadPadSurface Surface, HaulBuilderOptions Opt, int FirstIndex)
	{
		GuidanceTiming.Result Timing = Result.DetailedGuidanceTime;
		if (Timing != null && (!(Surface.RoadStageHours <= 0.0) || !(Surface.BladeShapingHours <= 0.0)))
		{
			double Factor = ((Opt.FieldEfficiency > 0.0 && Opt.FieldEfficiency <= 1.0) ? Opt.FieldEfficiency : 1.0);
			double LoadedS = 0.0;
			double UnloadedS = 0.0;
			Dictionary<LifecyclePlanner.Phase, double> PhaseSeconds = new Dictionary<LifecyclePlanner.Phase, double>(Timing.PhaseSeconds);
			Dictionary<int, double> RouteSeconds = new Dictionary<int, double>(Timing.RouteSeconds);
			for (int TripIndex = 0; TripIndex < Surface.RoadCourses.Count; TripIndex++)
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
				int PassNo = FirstIndex + TripIndex + 1;
				double Have = 0.0;
				RouteSeconds.TryGetValue(PassNo, out Have);
				RouteSeconds[PassNo] = Have + Course.ProductiveSeconds;
			}
			double MotionS = LoadedS + UnloadedS;
			if (MotionS <= 0.0)
			{
				MotionS = Surface.RoadStageHours * Factor * 3600.0;
			}
			double AllowanceS = Surface.RoadStageHours * 3600.0 - MotionS;
			if (AllowanceS < 0.0)
			{
				AllowanceS = 0.0;
			}
			double BladeS = Surface.BladeShapingHours * 3600.0;
			List<GuidanceTiming.CurveViolation> Violations = new List<GuidanceTiming.CurveViolation>(Timing.CurveViolations);
			Result.DetailedGuidanceTime = new GuidanceTiming.Result(PhaseSeconds, Timing.PhaseDistanceM, RouteSeconds, Timing.RouteDistanceM, Timing.MotionSeconds + MotionS, Timing.ConstantSpeedSeconds + MotionS, Timing.EventSeconds + BladeS, Timing.FieldEfficiencyAllowanceSeconds + AllowanceS, Timing.DistanceM, Timing.LoadedSeconds + LoadedS, Timing.LoadedDistanceM, Timing.UnloadedSeconds + UnloadedS, Timing.UnloadedDistanceM, Timing.CurvatureLimitedDistanceM, Timing.MotionBlockCount, Timing.CurvatureConstraintCount, Timing.ForcedStopCount, Timing.MinimumObservedCurveRadiusM, Violations);
		}
	}

	/// <summary>
	/// Adds seconds to one lifecycle phase, creating the entry when the field plan had none.
	/// </summary>
	/// <param name="PhaseSeconds">Phase clock being extended.</param>
	/// <param name="Phase">Phase that owns the seconds.</param>
	/// <param name="Seconds">Productive seconds to add. Zero is left unchanged.</param>
	private static void AddPhaseSeconds(Dictionary<LifecyclePlanner.Phase, double> PhaseSeconds, LifecyclePlanner.Phase Phase, double Seconds)
	{
		if (Seconds != 0.0)
		{
			double Have = 0.0;
			PhaseSeconds.TryGetValue(Phase, out Have);
			PhaseSeconds[Phase] = Have + Seconds;
		}
	}

	/// <summary>
	/// Zero-based index of the first road trip in the published route.
	/// When field guidance already used that pass number, the road routes start after it.
	/// </summary>
	/// <param name="Result">Run whose route and guidance points are already published.</param>
	/// <param name="RoadPasses">Road and pad trips appended to that route.</param>
	/// <returns>Zero-based index. The first road pass number is this value plus one.</returns>
	private static int FirstRoadPassIndex(HaulBuilderResult Result, IReadOnlyList<Pass> RoadPasses)
	{
		int NextPass = 1;
		for (int Index3 = 0; Index3 < Result.GuidancePoints.Count; Index3++)
		{
			int After2 = Result.GuidancePoints[Index3].PassNo + 1;
			if (After2 > NextPass)
			{
				NextPass = After2;
			}
		}
		if (Result.Guidance != null)
		{
			for (int Index2 = 0; Index2 < Result.Guidance.Points.Count; Index2++)
			{
				int After = Result.Guidance.Points[Index2].PassNo + 1;
				if (After > NextPass)
				{
					NextPass = After;
				}
			}
		}
		int First = NextPass - 1;
		if (Result.Route == null || RoadPasses.Count == 0)
		{
			return First;
		}
		for (int Index = 0; Index < Result.Route.OrderedPasses.Count; Index++)
		{
			if (Result.Route.OrderedPasses[Index] == RoadPasses[0] && Index + 1 >= NextPass)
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
	private static string RoadActionName(TripGuidance.GuidanceAction Action)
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
	private static string RoadGuidanceInstruction(string Action, double DepthMm)
	{
		return Action switch
		{
			"CUT" => string.Format(CultureInfo.InvariantCulture, "Road or pad: cut approximately {0:F0} mm", DepthMm), 
			"FILL" => string.Format(CultureInfo.InvariantCulture, "Road or pad: fill approximately {0:F0} mm", DepthMm), 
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
	private static double BearingFromEastRad(double HeadingRad)
	{
		double Degrees = 90.0 - HeadingRad * 180.0 / Math.PI;
		Degrees %= 360.0;
		if (Degrees < 0.0)
		{
			Degrees += 360.0;
		}
		return Degrees;
	}

	private static double MeanDepthMm(List<((int Bx, int By) Cell, double DepthM)> Cells)
	{
		if (Cells.Count == 0)
		{
			return 0.0;
		}
		double Sum = 0.0;
		for (int Index = 0; Index < Cells.Count; Index++)
		{
			Sum += Math.Abs(Cells[Index].DepthM);
		}
		return Sum / (double)Cells.Count * 1000.0;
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
	private static void PlaceRoadBeforeCorrecting(Grid Grid, RoadPadSurface Surface, HaulBuilderOptions Opt, List<Pass> Passes, double[,] CutLeft, double[,] FillLeft, HaulWorkLedger Ledger)
	{
		if (Surface.StagePasses != null)
		{
			return;
		}
		double[,] Survey = (double[,])Grid.Existing.Clone();
		try
		{
			RoadPadBuild.AccountBeforeRoadStage(Grid, Surface, Passes);
			List<Pass> RoadPasses = RoadPadBuild.BuildPasses(Grid, Surface, Opt);
			RoadPadBuild.HandReserveToCorrecting(Grid, Surface, RoadPasses, CutLeft, FillLeft, Ledger);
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
	private static void FinishRoads(HaulBuilderResult Result, Grid Grid, FlowField Flow, RoadPadSurface Surface, HaulBuilderOptions Opt, PassResult PlannedPasses, Route PlannedRoute)
	{
		double[,] Survey = (double[,])Grid.Existing.Clone();
		List<Pass> RoadPasses;
		if (Surface.StagePasses != null)
		{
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
		InsertRoadPasses(Result, PlannedPasses, PlannedRoute, RoadPasses);
		if (Result.PassResult != PlannedPasses || Result.Route != PlannedRoute)
		{
			InsertRoadPasses(Result, Result.PassResult, Result.Route, RoadPasses);
		}
		List<Pass> Finished = PlannedPasses.Passes;
		if (Result.PassResult != null && Result.PassResult.Passes != Finished)
		{
			Result.PassResult.Passes.Clear();
			Result.PassResult.Passes.AddRange(Finished);
		}
		if (Result.Route != null && Result.Route.OrderedPasses != Finished)
		{
			Result.Route.OrderedPasses.Clear();
			Result.Route.OrderedPasses.AddRange(Finished);
			Result.Route.Order = Enumerable.Range(0, Finished.Count).ToList();
		}
		RoadPadBuild.RequireRoadBalance(Surface);
		if ((Result.PassResult != null) && (Result.PassResult.Passes != Finished))
		{
			Result.PassResult.Passes.Clear();
			Result.PassResult.Passes.AddRange(Finished);
		}

		Result.Messages.Add(RoadPadBuild.FormatReserveLine(Surface));
		PublishRoadGuidance(Result, Grid, Surface, Opt, RoadPasses);
		int Handled = RoadPadBuild.CountCutBelowAndFilled(Grid, Surface, PlannedPasses.Passes);
		if (Result.PassResult != null && Result.PassResult != PlannedPasses)
		{
			Handled = Math.Max(Handled, RoadPadBuild.CountCutBelowAndFilled(Grid, Surface, Result.PassResult.Passes));
		}
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Double-handled cells: {0}.", Handled));
		if (Handled > 0)
		{
			throw new InvalidOperationException("A cell was cut below the surface it aims at and also filled. Double-handled cells: " + Handled.ToString(CultureInfo.InvariantCulture) + ".");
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
	private static void PublishRoadDesign(HaulBuilderResult Result, Grid Grid, FlowField Flow, RoadPadSurface Surface, HaulBuilderOptions Opt)
	{
		RoadPadBuild.PublishFinal(Grid, Surface);
		Result.PngBytesByName["main"] = Render.RenderPng(Grid, Flow, Opt.PixelsPerCell, Opt.FlowArrowStrideCells);
		Result.CsvTextByName["roads"] = Surface.FormatReport();
		Result.Messages.Add(string.Format(CultureInfo.InvariantCulture, "Roads and pads: fill {0:F1} BCY, field shift {1:F3} ft, road stage {2:F2} h, pan {3:F1} BCY, blade {4:F1} BCY, blade shaping {5:F2} h.", Surface.RoadFillBcy, Surface.FieldShiftFt, Surface.RoadStageHours, Surface.PanHaulBcy, Surface.BladeMoveBcy, Surface.BladeShapingHours));
		string Stage = Surface.FormatStage();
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
	private static void InsertRoadPasses(HaulBuilderResult Result, PassResult? Passes, Route? Route, List<Pass> RoadPasses)
	{
		if (Passes == null || RoadPasses.Count == 0)
		{
			return;
		}
		int InsertAt = IndexBeforeLaterPhase(Passes.Passes);
		int Added = 0;
		foreach (Pass RoadPass2 in RoadPasses)
		{
			if (!Passes.Passes.Contains(RoadPass2))
			{
				Passes.Passes.Insert(InsertAt + Added, RoadPass2);
				Added++;
			}
		}
		if (Added > 0 && Result.HaulOptimization != null && Passes.Passes == Result.HaulOptimization.PassResult.Passes && Result.HaulOptimization.CorrectingStartsAtRoute > InsertAt)
		{
			Result.HaulOptimization.CorrectingStartsAtRoute += Added;
		}
		if (Route == null)
		{
			return;
		}
		if (Route.OrderedPasses != Passes.Passes)
		{
			int RouteAt = IndexBeforeLaterPhase(Route.OrderedPasses);
			int RouteAdded = 0;
			foreach (Pass RoadPass in RoadPasses)
			{
				if (!Route.OrderedPasses.Contains(RoadPass))
				{
					Route.OrderedPasses.Insert(RouteAt + RouteAdded, RoadPass);
					RouteAdded++;
				}
			}
		}
		Route.Order.Clear();
		for (int Index = 0; Index < Route.OrderedPasses.Count; Index++)
		{
			Route.Order.Add(Passes.Passes.IndexOf(Route.OrderedPasses[Index]));
		}
	}

	/// <summary>
	/// Index of the first correcting or finishing trip. The road stage belongs in front of it.
	/// </summary>
	/// <param name="Passes">Trips in planner order.</param>
	/// <returns>The index. The count when every trip is still a flow phase.</returns>
	private static int IndexBeforeLaterPhase(IReadOnlyList<Pass> Passes)
	{
		for (int Index = 0; Index < Passes.Count; Index++)
		{
			Pass Current = Passes[Index];
			if (Current.Stage == HaulStage.Correcting || Current.Finishing)
			{
				return Index;
			}
		}
		return Passes.Count;
	}

	/// <summary>
	/// Executes the clone options operation.
	/// </summary>
	/// <param name="Options">Configuration controlling the operation.</param>
	/// <returns>The resulting clone options.</returns>
	internal static HaulBuilderOptions CloneOptions(HaulBuilderOptions Options)
	{
		HaulBuilderOptions Copy = new HaulBuilderOptions
		{
			AgdPath = Options.AgdPath,
			GridSizeFt = Options.GridSizeFt,
			ToleranceMm = Options.ToleranceMm,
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
			PixelsPerCell = Options.PixelsPerCell,
			FlowArrowStrideCells = Options.FlowArrowStrideCells,
			ZoneCount = Options.ZoneCount,
			IncludeCutFillPairCsv = Options.IncludeCutFillPairCsv,
			IncludeCutFillPairPng = Options.IncludeCutFillPairPng,
			IncludeGuidancePng = Options.IncludeGuidancePng,
			IncludeGuidanceCsv = Options.IncludeGuidanceCsv,
			TurnSpeedMph = Options.TurnSpeedMph,
			GradeSpeedMph = Options.GradeSpeedMph,
			MinimumTurningDiameterFt = Options.MinimumTurningDiameterFt,
			EquipmentLengthFt = Options.EquipmentLengthFt,
			MinimumWorkLengthFt = Options.MinimumWorkLengthFt,
			EnableMinimumWorkLength = Options.EnableMinimumWorkLength,
			WaypointTurnThresholdDeg = Options.WaypointTurnThresholdDeg,
			IncludeAnimationGif = Options.IncludeAnimationGif,
			IncludeAnimationFrames = Options.IncludeAnimationFrames,
			AnimationStride = Options.AnimationStride,
			AnimationPixelsPerCell = Options.AnimationPixelsPerCell,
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
			RandomSeed = Options.RandomSeed,
			EnableDebugTrace = Options.EnableDebugTrace,
			DebugTracePath = Options.DebugTracePath,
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
			ReserveMaxDepthFt = Options.ReserveMaxDepthFt
		};
		CopyOptimization(Options.Optimization, Copy.Optimization);
		CopyGuidance(Options.Guidance, Copy.Guidance);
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
		return Copy;
	}

	/// <summary>
	/// Copies tractor and diesel-price inputs onto the clone.
	/// </summary>
	/// <param name="Source">Inputs on the caller's options.</param>
	/// <param name="Destination">Inputs on the cloned options.</param>
	private static void CopyDiesel(DieselOptions Source, DieselOptions Destination)
	{
		if (Source == null)
		{
			throw new ArgumentNullException("Source");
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

	private static void CopyPonding(PondingOptions Source, PondingOptions Destination)
	{
		Destination.Optimize = Source.Optimize;
		Destination.ObjectiveMode = Source.ObjectiveMode;
		Destination.Audit = Source.Audit;
		Destination.NoImplicitAudit = Source.NoImplicitAudit;
		Destination.TargetSpillOutlets = Source.TargetSpillOutlets;
		Destination.SpillToleranceFt = Source.SpillToleranceFt;
		Destination.Weight = Source.Weight;
		Destination.CheckpointInterval = Source.CheckpointInterval;
		Destination.WhiteBoxToolsPath = Source.WhiteBoxToolsPath;
		Destination.WhiteBoxToolsWorkDirectory = Source.WhiteBoxToolsWorkDirectory;
		Destination.WarnDepthFt = Source.WarnDepthFt;
		Destination.WarnVolumeBcy = Source.WarnVolumeBcy;
		Destination.DesignRainfallIn = Source.DesignRainfallIn;
		Destination.FailOnWarn = Source.FailOnWarn;
		Destination.IncludeMap = Source.IncludeMap;
		Destination.MapPixelsPerCell = Source.MapPixelsPerCell;
		Destination.OutletSpecs.AddRange(Source.OutletSpecs);
		Destination.OutletPolygonSpecs.AddRange(Source.OutletPolygonSpecs);
	}

	private static HaulRouteBanding.Result BandProductionRoute(IReadOnlyList<Pass> Passes, HashSet<(int Bx, int By)> EdgeCutCells, HashSet<(int Bx, int By)> EdgeFillCells, HaulBuilderOptions Opt, ObstacleField Obstacles)
	{
		return HaulRouteBanding.Apply(Passes, EdgeCutCells, EdgeFillCells, 1500, GradeReturn: true, DirectionAware: true, Opt.UnloadedTravelSpeedMph, Opt.TurnSpeedMph, Opt.MinimumTurningDiameterFt, Obstacles, 8, Opt.Optimization.RouteReorderWindow, 12, Opt.Optimization.OptimizeRouteOrderByDistance);
	}

	/// <summary>
	/// Executes the copy optimization operation.
	/// </summary>
	/// <param name="Source">The source used by the operation.</param>
	/// <param name="Destination">The destination used by the operation.</param>
	private static void CopyOptimization(HaulOptimizationOptions Source, HaulOptimizationOptions Destination)
	{
		Destination.EnableRouteConsolidation = Source.EnableRouteConsolidation;
		Destination.RouteConsolidationGroupSize = Source.RouteConsolidationGroupSize;
		Destination.RouteConsolidationMaximumCycles = Source.RouteConsolidationMaximumCycles;
		Destination.PairRefinementRounds = Source.PairRefinementRounds;
		Destination.EnableMultiRouteExchange = Source.EnableMultiRouteExchange;
		Destination.MultiRouteExchangeRounds = Source.MultiRouteExchangeRounds;
		Destination.MultiRouteExchangeGroupSize = Source.MultiRouteExchangeGroupSize;
		Destination.MultiRouteExchangeMaximumGroups = Source.MultiRouteExchangeMaximumGroups;
		Destination.MultiRouteExchangeMinimumImprovementM = Source.MultiRouteExchangeMinimumImprovementM;
		Destination.EnableCycleChainOptimization = Source.EnableCycleChainOptimization;
		Destination.CycleChainRounds = Source.CycleChainRounds;
		Destination.CycleChainCandidatesPerRoute = Source.CycleChainCandidatesPerRoute;
		Destination.CycleChainMinimumImprovementSeconds = Source.CycleChainMinimumImprovementSeconds;
		Destination.RouteReorderWindow = Source.RouteReorderWindow;
		Destination.EnableEarlyFullStripBanding = Source.EnableEarlyFullStripBanding;
		Destination.OptimizeRouteOrderByDistance = Source.OptimizeRouteOrderByDistance;
		Destination.ClusterModeAverageWindow = Source.ClusterModeAverageWindow;
		Destination.ClusterModeLoadFraction = Source.ClusterModeLoadFraction;
		Destination.MinTripLoadPct = Source.MinTripLoadPct;
		Destination.MultiPassReachFt = Source.MultiPassReachFt;
		Destination.BulkMaxDepthPerPassFt = Source.BulkMaxDepthPerPassFt;
		Destination.MaxFragmentsPerTrip = Source.MaxFragmentsPerTrip;
		Destination.MaxCleanupSweeps = Source.MaxCleanupSweeps;
		Destination.LandPlaneMaxMoveMm = Source.LandPlaneMaxMoveMm;
		Destination.GradeToleranceMm = Source.GradeToleranceMm;
		Destination.TurnPenaltyS = Source.TurnPenaltyS;
		Destination.RunPenaltyS = Source.RunPenaltyS;
		Destination.OutsidePenaltyS = Source.OutsidePenaltyS;
		Destination.MaxBladeUpTransitM = Source.MaxBladeUpTransitM;
		Destination.FlowLoading = Source.FlowLoading;
	}

	/// <summary>
	/// Copies Dubins guidance rules onto the clone's own group.
	/// </summary>
	/// <param name="Source">Rules to read.</param>
	/// <param name="Destination">Rules on the cloned options.</param>
	private static void CopyGuidance(GuidanceOptions Source, GuidanceOptions Destination)
	{
		Destination.ShortJointRadii = Source.ShortJointRadii;
		Destination.ConnectorTieFraction = Source.ConnectorTieFraction;
		Destination.ConnectorTieRadii = Source.ConnectorTieRadii;
		Destination.SteerHeadingDeg = Source.SteerHeadingDeg;
		Destination.MaxCorrectingLines = Source.MaxCorrectingLines;
		Destination.LeftoverRatio = Source.LeftoverRatio;
		Destination.MergeRouteRadii = Source.MergeRouteRadii;
		Destination.EndFragmentSpanRadii = Source.EndFragmentSpanRadii;
		Destination.EndFragmentGapRadii = Source.EndFragmentGapRadii;
		Destination.NearEmptyRadii = Source.NearEmptyRadii;
		Destination.NearEmptyBowlFraction = Source.NearEmptyBowlFraction;
		Destination.ArcSpeedMph = Source.ArcSpeedMph;
		Destination.GradeLaneSpeedMph = Source.GradeLaneSpeedMph;
		Destination.AllowLeaveField = Source.AllowLeaveField;
	}

	/// <summary>
	/// Executes the validate options operation.
	/// </summary>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void ValidateOptions(HaulBuilderOptions Options)
	{
		DebugTrace.RequirePath(Options);
		Positive(Options.GridSizeFt, "GridSizeFt");
		if (!double.IsFinite(Options.ToleranceMm) || Options.ToleranceMm < 0.0)
		{
			throw new ArgumentOutOfRangeException("ToleranceMm");
		}
		Positive(Options.ScraperCapacityLcy, "ScraperCapacityLcy");
		Positive(Options.SwellFactor, "SwellFactor");
		Positive(Options.CutFillRatio, "CutFillRatio");
		Positive(Options.MaxDepthMm, "MaxDepthMm");
		Positive(Options.BladeWidthMm, "BladeWidthMm");
		if (!double.IsFinite(Options.FieldEfficiency) || Options.FieldEfficiency <= 0.0 || Options.FieldEfficiency > 1.0)
		{
			throw new ArgumentOutOfRangeException("FieldEfficiency");
		}
		Positive(Options.CutSpeedMph, "CutSpeedMph");
		Positive(Options.LoadedTravelSpeedMph, "LoadedTravelSpeedMph");
		Positive(Options.FillSpeedMph, "FillSpeedMph");
		Positive(Options.UnloadedTravelSpeedMph, "UnloadedTravelSpeedMph");
		Positive(Options.TurnSpeedMph, "TurnSpeedMph");
		Positive(Options.GradeSpeedMph, "GradeSpeedMph");
		Positive(Options.AccelerationTimeS, "AccelerationTimeS");
		Positive(Options.DecelerationTimeS, "DecelerationTimeS");
		Positive(Options.MinimumTurningDiameterFt, "MinimumTurningDiameterFt");
		Positive(Options.EquipmentLengthFt, "EquipmentLengthFt");
		if (!double.IsFinite(Options.MinimumWorkLengthFt) || Options.MinimumWorkLengthFt < 0.0)
		{
			throw new ArgumentOutOfRangeException("MinimumWorkLengthFt");
		}
		Positive(Options.EquipmentWidthFt, "EquipmentWidthFt");
		if (!double.IsFinite(Options.WaypointTurnThresholdDeg) || Options.WaypointTurnThresholdDeg < 0.0 || Options.WaypointTurnThresholdDeg > 180.0)
		{
			throw new ArgumentOutOfRangeException("WaypointTurnThresholdDeg");
		}
		if (Options.PixelsPerCell <= 0)
		{
			throw new ArgumentOutOfRangeException("PixelsPerCell");
		}
		if (Options.FlowArrowStrideCells < 0)
		{
			throw new ArgumentOutOfRangeException("FlowArrowStrideCells");
		}
		if (Options.ZoneCount < 0)
		{
			throw new ArgumentOutOfRangeException("ZoneCount");
		}
		if (Options.RandomRouteImageCount < 0)
		{
			throw new ArgumentOutOfRangeException("RandomRouteImageCount");
		}
		if (Options.RouteGuidanceImageCount < 0)
		{
			throw new ArgumentOutOfRangeException("RouteGuidanceImageCount");
		}
		if (Options.RandomRouteTripletCount < 0)
		{
			throw new ArgumentOutOfRangeException("RandomRouteTripletCount");
		}
		if (Options.AnimationStride <= 0)
		{
			throw new ArgumentOutOfRangeException("AnimationStride");
		}
		if (Options.AnimationPixelsPerCell <= 0)
		{
			throw new ArgumentOutOfRangeException("AnimationPixelsPerCell");
		}
		if (!string.Equals(Options.AnimationMode, "cutfill", StringComparison.OrdinalIgnoreCase) && !string.Equals(Options.AnimationMode, "topology", StringComparison.OrdinalIgnoreCase))
		{
			throw new ArgumentException("AnimationMode must be 'cutfill' or 'topology'.", "AnimationMode");
		}
		if (Options.EnablePivot)
		{
			Positive(Options.PivotWheelbaseFt, "PivotWheelbaseFt");
			if (!double.IsFinite(Options.PivotClearanceFt) || Options.PivotClearanceFt < 0.0)
			{
				throw new ArgumentOutOfRangeException("PivotClearanceFt");
			}
			if (!double.IsFinite(Options.PivotMoveCost) || Options.PivotMoveCost < 0.0)
			{
				throw new ArgumentOutOfRangeException("PivotMoveCost");
			}
			if (Options.PivotPixelsPerCell <= 0)
			{
				throw new ArgumentOutOfRangeException("PivotPixelsPerCell");
			}
			if (Options.PivotAnimationStride <= 0)
			{
				throw new ArgumentOutOfRangeException("PivotAnimationStride");
			}
			if (!string.Equals(Options.PivotMode, "cutfill", StringComparison.OrdinalIgnoreCase) && !string.Equals(Options.PivotMode, "topology", StringComparison.OrdinalIgnoreCase))
			{
				throw new ArgumentException("PivotMode must be 'cutfill' or 'topology'.", "PivotMode");
			}
		}
		ValidateOptimizationOptions(Options);
		ValidateGuidanceOptions(Options.Guidance);
		ValidatePondingOptions(Options.Ponding);
		DieselCost.Validate(Options.Diesel);
		RoadPadBuild.Validate(Options);
		static void Positive(double Value, string Name)
		{
			if (!double.IsFinite(Value) || Value <= 0.0)
			{
				throw new ArgumentOutOfRangeException(Name, "Value must be finite and greater than zero.");
			}
		}
	}

	/// <summary>
	/// Rejects a Dubins rule that is not a finite limit.
	/// </summary>
	/// <param name="Rules">Guidance rules to check.</param>
	private static void ValidateGuidanceOptions(GuidanceOptions Rules)
	{
		if (Rules == null)
		{
			throw new ArgumentNullException("Rules");
		}
		NonNegative(Rules.ShortJointRadii, "ShortJointRadii");
		NonNegative(Rules.ConnectorTieFraction, "ConnectorTieFraction");
		NonNegative(Rules.ConnectorTieRadii, "ConnectorTieRadii");
		if (!double.IsFinite(Rules.SteerHeadingDeg) || Rules.SteerHeadingDeg < 0.0 || Rules.SteerHeadingDeg > 180.0)
		{
			throw new ArgumentOutOfRangeException("SteerHeadingDeg");
		}
		if (Rules.MaxCorrectingLines < 1)
		{
			throw new ArgumentOutOfRangeException("MaxCorrectingLines");
		}
		Positive(Rules.LeftoverRatio, "LeftoverRatio");
		NonNegative(Rules.MergeRouteRadii, "MergeRouteRadii");
		NonNegative(Rules.EndFragmentSpanRadii, "EndFragmentSpanRadii");
		NonNegative(Rules.EndFragmentGapRadii, "EndFragmentGapRadii");
		NonNegative(Rules.NearEmptyRadii, "NearEmptyRadii");
		if (!double.IsFinite(Rules.NearEmptyBowlFraction) || Rules.NearEmptyBowlFraction < 0.0 || Rules.NearEmptyBowlFraction > 1.0)
		{
			throw new ArgumentOutOfRangeException("NearEmptyBowlFraction");
		}
		Positive(Rules.ArcSpeedMph, "ArcSpeedMph");
		Positive(Rules.GradeLaneSpeedMph, "GradeLaneSpeedMph");
		static void NonNegative(double Value, string Name)
		{
			if (!double.IsFinite(Value) || Value < 0.0)
			{
				throw new ArgumentOutOfRangeException(Name, "Value must be finite and zero or greater.");
			}
		}
		static void Positive(double Value, string Name)
		{
			if (!double.IsFinite(Value) || Value <= 0.0)
			{
				throw new ArgumentOutOfRangeException(Name, "Value must be finite and greater than zero.");
			}
		}
	}

	/// <summary>Rejects a ponding setting that is not a finite limit.</summary>
	/// <param name="Options">Ponding settings to check.</param>
	private static void ValidatePondingOptions(PondingOptions Options)
	{
		if (!double.IsFinite(Options.SpillToleranceFt) || Options.SpillToleranceFt < 0.0)
		{
			throw new ArgumentOutOfRangeException("SpillToleranceFt");
		}
		if (!double.IsFinite(Options.Weight) || Options.Weight < 0.0)
		{
			throw new ArgumentOutOfRangeException("Weight");
		}
		if (Options.CheckpointInterval < 0)
		{
			throw new ArgumentOutOfRangeException("CheckpointInterval");
		}
		if (!double.IsFinite(Options.WarnDepthFt) || Options.WarnDepthFt < 0.0)
		{
			throw new ArgumentOutOfRangeException("WarnDepthFt");
		}
		if (!double.IsFinite(Options.WarnVolumeBcy) || Options.WarnVolumeBcy < 0.0)
		{
			throw new ArgumentOutOfRangeException("WarnVolumeBcy");
		}
		if (!double.IsFinite(Options.DesignRainfallIn) || Options.DesignRainfallIn < 0.0)
		{
			throw new ArgumentOutOfRangeException("DesignRainfallIn");
		}
		if (Options.MapPixelsPerCell <= 0)
		{
			throw new ArgumentOutOfRangeException("MapPixelsPerCell");
		}
	}

	/// <summary>
	/// Executes the validate optimization options operation.
	/// </summary>
	/// <param name="Options">Configuration controlling the operation.</param>
	private static void ValidateOptimizationOptions(HaulBuilderOptions Options)
	{
		HaulOptimizationOptions Optimization = Options.Optimization;
		if (Optimization.PairRefinementRounds < 0)
		{
			throw new ArgumentOutOfRangeException("PairRefinementRounds");
		}
		if (Optimization.RouteReorderWindow < 0)
		{
			throw new ArgumentOutOfRangeException("RouteReorderWindow");
		}
		if (Optimization.ClusterModeAverageWindow < 1)
		{
			throw new ArgumentOutOfRangeException("ClusterModeAverageWindow");
		}
		if (!double.IsFinite(Optimization.ClusterModeLoadFraction) || Optimization.ClusterModeLoadFraction < 0.0 || Optimization.ClusterModeLoadFraction > 1.0)
		{
			throw new ArgumentOutOfRangeException("ClusterModeLoadFraction");
		}
		if (Optimization.EnableRouteConsolidation && Optimization.RouteConsolidationGroupSize < 3)
		{
			throw new ArgumentOutOfRangeException("RouteConsolidationGroupSize");
		}
		if (Optimization.EnableRouteConsolidation && Optimization.RouteConsolidationMaximumCycles <= 0)
		{
			throw new ArgumentOutOfRangeException("RouteConsolidationMaximumCycles");
		}
		if (Optimization.EnableMultiRouteExchange)
		{
			if (Optimization.MultiRouteExchangeRounds <= 0)
			{
				throw new ArgumentOutOfRangeException("MultiRouteExchangeRounds");
			}
			if (Optimization.MultiRouteExchangeGroupSize < 3)
			{
				throw new ArgumentOutOfRangeException("MultiRouteExchangeGroupSize");
			}
			if (Optimization.MultiRouteExchangeMaximumGroups <= 0)
			{
				throw new ArgumentOutOfRangeException("MultiRouteExchangeMaximumGroups");
			}
			if (!double.IsFinite(Optimization.MultiRouteExchangeMinimumImprovementM) || Optimization.MultiRouteExchangeMinimumImprovementM < 0.0)
			{
				throw new ArgumentOutOfRangeException("MultiRouteExchangeMinimumImprovementM");
			}
		}
		if (Optimization.EnableCycleChainOptimization)
		{
			if (Optimization.CycleChainRounds <= 0)
			{
				throw new ArgumentOutOfRangeException("CycleChainRounds");
			}
			if (Optimization.CycleChainCandidatesPerRoute <= 0)
			{
				throw new ArgumentOutOfRangeException("CycleChainCandidatesPerRoute");
			}
			if (!double.IsFinite(Optimization.CycleChainMinimumImprovementSeconds) || Optimization.CycleChainMinimumImprovementSeconds < 0.0)
			{
				throw new ArgumentOutOfRangeException("CycleChainMinimumImprovementSeconds");
			}
		}
		if (!double.IsFinite(Optimization.MinTripLoadPct) || Optimization.MinTripLoadPct < 0.0 || Optimization.MinTripLoadPct > 1.0)
		{
			throw new ArgumentOutOfRangeException("MinTripLoadPct");
		}
		if (!double.IsFinite(Optimization.MultiPassReachFt) || Optimization.MultiPassReachFt < 0.0)
		{
			throw new ArgumentOutOfRangeException("MultiPassReachFt");
		}
		if (!double.IsFinite(Optimization.BulkMaxDepthPerPassFt) || Optimization.BulkMaxDepthPerPassFt < 0.0)
		{
			throw new ArgumentOutOfRangeException("BulkMaxDepthPerPassFt");
		}
		if (Optimization.MaxFragmentsPerTrip < 1)
		{
			throw new ArgumentOutOfRangeException("MaxFragmentsPerTrip");
		}
		if (Optimization.MaxCleanupSweeps < 0)
		{
			throw new ArgumentOutOfRangeException("MaxCleanupSweeps");
		}
		if (!double.IsFinite(Optimization.LandPlaneMaxMoveMm) || Optimization.LandPlaneMaxMoveMm < 0.0)
		{
			throw new ArgumentOutOfRangeException("LandPlaneMaxMoveMm");
		}
		if (!double.IsFinite(Optimization.GradeToleranceMm) || Optimization.GradeToleranceMm < 0.0)
		{
			throw new ArgumentOutOfRangeException("GradeToleranceMm");
		}
		if (!double.IsFinite(Optimization.TurnPenaltyS) || Optimization.TurnPenaltyS < 0.0)
		{
			throw new ArgumentOutOfRangeException("TurnPenaltyS");
		}
		if (!double.IsFinite(Optimization.RunPenaltyS) || Optimization.RunPenaltyS < 0.0)
		{
			throw new ArgumentOutOfRangeException("RunPenaltyS");
		}
		if (!double.IsFinite(Optimization.OutsidePenaltyS) || Optimization.OutsidePenaltyS < 0.0)
		{
			throw new ArgumentOutOfRangeException("OutsidePenaltyS");
		}
	}

	/// <summary>Retains stable reasons for work deferred before compact preflight.</summary>
	private static IReadOnlyList<HaulDeferredWork> PreserveExistingDeferredReasons(IReadOnlyList<HaulDeferredWork> Current, IReadOnlyList<HaulDeferredWork> Existing)
	{
		Dictionary<(HaulLaneBuilder.WorkKind Kind, (int Bx, int By) Cell, int LayerIndex), string> Reasons = Existing.ToDictionary((HaulDeferredWork Entry) => (Kind: Entry.Kind, Cell: Entry.Cell, LayerIndex: Entry.LayerIndex), (HaulDeferredWork Entry) => Entry.Reason);
		string value;
		return Current.Select((HaulDeferredWork Entry) => (!Reasons.TryGetValue((Entry.Kind, Entry.Cell, Entry.LayerIndex), out value)) ? Entry : new HaulDeferredWork(Entry.Kind, Entry.Cell, Entry.LayerIndex, Entry.DepthM, Entry.VolumeBcy, value)).ToList();
	}
}

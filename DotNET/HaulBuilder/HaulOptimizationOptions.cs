namespace HaulBuilder
{
    /// <summary>
    /// Advanced tuning for haul selection and route order. Route order,
    /// banding, and the cluster window apply to every plan. Fixed correctness
    /// policy is intentionally not optional.
    /// </summary>
    public sealed class HaulOptimizationOptions
    {
        /// <summary>
        /// Gets or sets whether capacity-flexible route consolidation runs.
        /// A plan whose passes already have ribbon order keeps those passes.
        /// </summary>
        public Boolean EnableRouteConsolidation { get; set; } = true;

        /// <summary>Gets or sets the maximum routes pooled in one consolidation transaction.</summary>
        public Int32 RouteConsolidationGroupSize { get; set; } = 8;

        /// <summary>Gets or sets the maximum cycles removed by consolidation.</summary>
        public Int32 RouteConsolidationMaximumCycles { get; set; } = 50;

        /// <summary>
        /// Gets or sets deterministic equal-load fill-pair refinement rounds.
        /// A ribbon plan keeps the passes the search built. Zero skips
        /// refinement on every other plan.
        /// </summary>
        public Int32 PairRefinementRounds { get; set; } = 8;

        /// <summary>Gets or sets whether the slower closed multi-route exchange runs.</summary>
        public Boolean EnableMultiRouteExchange { get; set; }

        /// <summary>Gets or sets bounded multi-route exchange rounds.</summary>
        public Int32 MultiRouteExchangeRounds { get; set; } = 2;

        /// <summary>Gets or sets maximum routes in one multi-route exchange.</summary>
        public Int32 MultiRouteExchangeGroupSize { get; set; } = 8;

        /// <summary>Gets or sets maximum committed multi-route exchanges.</summary>
        public Int32 MultiRouteExchangeMaximumGroups { get; set; } = 100;

        /// <summary>Gets or sets minimum compact-guidance improvement per exchange.</summary>
        public Double MultiRouteExchangeMinimumImprovementM { get; set; } = 1.0;

        /// <summary>
        /// Gets or sets whether exact-gated field-wide fill-chain refinement runs.
        /// Disabled by default because promotion requires two full guidance builds;
        /// enable when trading build time for lower deterministic drive time.
        /// </summary>
        public Boolean EnableCycleChainOptimization { get; set; }

        /// <summary>Gets or sets field-wide fill-chain rounds.</summary>
        public Int32 CycleChainRounds { get; set; } = 1;

        /// <summary>Gets or sets exact candidates checked per route.</summary>
        public Int32 CycleChainCandidatesPerRoute { get; set; } = 1;

        /// <summary>Gets or sets minimum production-objective saving per chain exchange.</summary>
        public Double CycleChainMinimumImprovementSeconds { get; set; } = Constants.QUARTER_SCALE;

        /// <summary>Gets or sets route relocation search window; zero disables relocation.</summary>
        public Int32 RouteReorderWindow { get; set; } = 200;

        /// <summary>
        /// Gets or sets whether routes are driven as one-strip interior loads,
        /// then other interior loads, then the field-edge batch. The reorder
        /// window stays inside a band. On by default. Off is one travel sort
        /// of every load.
        /// </summary>
        public Boolean EnableEarlyFullStripBanding { get; set; } = true;

        /// <summary>
        /// Gets or sets whether the next load is chosen by metres. The score is
        /// the empty hop plus the turn arc. On by default. Off scores the same
        /// hop in seconds, with the turn at turn speed.
        /// </summary>
        public Boolean OptimizeRouteOrderByDistance { get; set; } = true;

        /// <summary>
        /// Gets or sets whether hauling prices each trip by seconds per yard.
        /// A positive window, with a positive fraction, compares the next flow
        /// trip with the cluster plan and the thin-cut plan. Zero keeps the
        /// flow ribbon for the whole field. The count is no longer a mean.
        /// </summary>
        public Int32 ClusterModeAverageWindow { get; set; } = 3;

        /// <summary>
        /// Gets or sets whether the cost selection is allowed to leave the flow ribbon.
        /// Zero keeps hauling on the ribbon. The default is one half, which leaves it on.
        /// </summary>
        public Double ClusterModeLoadFraction { get; set; } = 0.5;

        /// <summary>
        /// Gets or sets the load, as a fraction of the bowl, below which a flow
        /// or thin-cut trip is topped up from the leftover pool before it hauls.
        /// </summary>
        public Double MinTripLoadPct { get; set; } = SmallLoadRules.DEFAULT_MIN_TRIP_LOAD_PCT;

        /// <summary>
        /// Gets or sets how far, in feet, a leftover fragment may sit from the
        /// trip and still be added. Zero uses twice the turning diameter.
        /// </summary>
        public Double MultiPassReachFt { get; set; }

        /// <summary>
        /// Gets or sets the deepest cut, in feet, taken in one pass from a cell
        /// more than half a foot above design. Zero keeps the grid depth cap.
        /// </summary>
        public Double BulkMaxDepthPerPassFt { get; set; }

        /// <summary>
        /// Gets or sets how many cut or fill fragments one packed trip may visit.
        /// The default is 8.
        /// </summary>
        public Int32 MaxFragmentsPerTrip { get; set; } = SmallLoadRules.DEFAULT_MAX_FRAGMENTS_PER_TRIP;

        /// <summary>
        /// Gets or sets how many leftover headings are swept before the rest
        /// goes to the finishing pass. Each sweep is a serpentine of straight
        /// lines. The default is 2. Zero sends every leftover cell to finishing.
        /// </summary>
        public Int32 MaxCleanupSweeps { get; set; } = SmallLoadRules.DEFAULT_MAX_CLEANUP_SWEEPS;

        /// <summary>
        /// Gets or sets the deepest scrap, in millimetres, the land plane may take.
        /// A route under one percent of the bowl whose every cell is within this of
        /// target is handed to the finishing pass. The default is 25 mm. Zero uses that default.
        /// </summary>
        public Double LandPlaneMaxMoveMm { get; set; } = SmallLoadRules.DEFAULT_LAND_PLANE_MAX_MOVE_MM;

        /// <summary>
        /// Gets or sets the grade tolerance in millimetres. A cell whose remaining
        /// cut or fill is within this of the design is done and is land-plane work.
        /// The scraper counts a cell as a hit only when the remainder is past it.
        /// The default is 25 mm, the same band as the land plane. Zero leaves only
        /// numeric dust as finished.
        /// </summary>
        public Double GradeToleranceMm { get; set; } = SmallLoadRules.DEFAULT_LAND_PLANE_MAX_MOVE_MM;

        /// <summary>
        /// Gets or sets the seconds charged for each turn beyond cut, carry,
        /// spread, turnaround, and grade return. Zero reproduces today's plans.
        /// </summary>
        public Double TurnPenaltyS { get; set; }

        /// <summary>
        /// Gets or sets the seconds charged for each cut or spread run beyond
        /// one of each. Zero reproduces today's plans.
        /// </summary>
        public Double RunPenaltyS { get; set; }

        /// <summary>
        /// Gets or sets the seconds charged for each connector that leaves the field.
        /// Zero reproduces today's plans.
        /// </summary>
        public Double OutsidePenaltyS { get; set; }

        /// <summary>
        /// Gets or sets the most blade-up travel one haul may drive between cut
        /// pieces, in metres. The default is 30. Zero or less does not split a haul.
        /// </summary>
        public Double MaxBladeUpTransitM { get; set; } = 30.0;

        /// <summary>
        /// Gets or sets how the flow stage builds a load. The default follows the ribbon.
        /// </summary>
        public FlowLoadingMethod FlowLoading { get; set; } = FlowLoadingMethod.Ribbon;

        /// <summary>Copies all resolved tuning values.</summary>
        internal HaulOptimizationOptions Clone() => new HaulOptimizationOptions
        {
            EnableRouteConsolidation = EnableRouteConsolidation,
            RouteConsolidationGroupSize = RouteConsolidationGroupSize,
            RouteConsolidationMaximumCycles = RouteConsolidationMaximumCycles,
            PairRefinementRounds = PairRefinementRounds,
            EnableMultiRouteExchange = EnableMultiRouteExchange,
            MultiRouteExchangeRounds = MultiRouteExchangeRounds,
            MultiRouteExchangeGroupSize = MultiRouteExchangeGroupSize,
            MultiRouteExchangeMaximumGroups = MultiRouteExchangeMaximumGroups,
            MultiRouteExchangeMinimumImprovementM = MultiRouteExchangeMinimumImprovementM,
            EnableCycleChainOptimization = EnableCycleChainOptimization,
            CycleChainRounds = CycleChainRounds,
            CycleChainCandidatesPerRoute = CycleChainCandidatesPerRoute,
            CycleChainMinimumImprovementSeconds = CycleChainMinimumImprovementSeconds,
            RouteReorderWindow = RouteReorderWindow,
            EnableEarlyFullStripBanding = EnableEarlyFullStripBanding,
            OptimizeRouteOrderByDistance = OptimizeRouteOrderByDistance,
            ClusterModeAverageWindow = ClusterModeAverageWindow,
            ClusterModeLoadFraction = ClusterModeLoadFraction,
            MinTripLoadPct = MinTripLoadPct,
            MultiPassReachFt = MultiPassReachFt,
            BulkMaxDepthPerPassFt = BulkMaxDepthPerPassFt,
            MaxFragmentsPerTrip = MaxFragmentsPerTrip,
            MaxCleanupSweeps = MaxCleanupSweeps,
            LandPlaneMaxMoveMm = LandPlaneMaxMoveMm,
            GradeToleranceMm = GradeToleranceMm,
            TurnPenaltyS = TurnPenaltyS,
            RunPenaltyS = RunPenaltyS,
            OutsidePenaltyS = OutsidePenaltyS,
            MaxBladeUpTransitM = MaxBladeUpTransitM,
            FlowLoading = FlowLoading,
        };
    }
}

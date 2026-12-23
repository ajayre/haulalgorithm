namespace HaulBuilder
{
    /// <summary>
    /// Tuning that still changes the haul list.
    /// Consolidation, pair refinement, the cluster window, the land-plane band,
    /// and the two off-by-default exchanges are fixed at the measured defaults.
    /// </summary>
    public sealed class HaulOptimizationOptions
    {
        /// <summary>Gets or sets route relocation search window. Zero disables relocation.</summary>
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
        /// Gets or sets whether the cost selection is allowed to leave the flow ribbon.
        /// Zero keeps hauling on the ribbon. The default is one half, which leaves it on.
        /// </summary>
        public Double ClusterModeLoadFraction { get; set; } = 0.5;

        /// <summary>
        /// Gets or sets the load, as a fraction of the bowl, below which a flow
        /// or thin-cut trip is topped up from the leftover pool before it hauls.
        /// This is not <see cref="HaulBuilderOptions.MinTripLoadPct"/>, which decides
        /// whether a finished haul is published.
        /// </summary>
        public Double PackingMinLoadPct { get; set; } = SmallLoadRules.DEFAULT_MIN_TRIP_LOAD_PCT;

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
        /// The default is 8. A value below 1 is rejected.
        /// </summary>
        public Int32 MaxFragmentsPerTrip { get; set; } = SmallLoadRules.DEFAULT_MAX_FRAGMENTS_PER_TRIP;

        /// <summary>
        /// Gets or sets how many leftover headings are swept before the rest
        /// goes to the finishing pass. Each sweep is a serpentine of straight
        /// lines. The default is 2. Zero sends every leftover cell to finishing.
        /// </summary>
        public Int32 MaxCleanupSweeps { get; set; } = SmallLoadRules.DEFAULT_MAX_CLEANUP_SWEEPS;

        /// <summary>
        /// Gets or sets whether the haul cost limit is fixed from a share of this job's loads.
        /// Off uses the first 500 flow trips, so a field with fewer never gets a limit.
        /// </summary>
        public Boolean ScaleCostBaseline { get; set; }

        /// <summary>
        /// Gets or sets the guided cost, as a multiple of the median load, above which a finished haul is left out.
        /// It is checked after guidance, so every stage is held to it. Zero is off. The haul search uses 3.
        /// </summary>
        public Double LateCostRatio { get; set; }

        /// <summary>
        /// Gets or sets the cut outside the grade band, in bank cubic yards per acre, that may be left to finishing.
        /// The dearest hauls are left first. Zero is off.
        /// </summary>
        public Double StopHaulingBcyPerAcre { get; set; }

        /// <summary>
        /// Gets or sets the miss, in millimetres, that is never left to finishing.
        /// A deeper spot is hauled, or reported when no haul reaches it. Zero is off.
        /// </summary>
        public Double DeepSpotMm { get; set; }

        /// <summary>
        /// Gets or sets whether the job ends with one drag coverage, blade at the target.
        /// The correcting stage then leaves light work to that coverage instead of turning it into hauls.
        /// </summary>
        public Boolean FinishDragPass { get; set; }

        /// <summary>
        /// Gets or sets how far a loaded scraper may drive to its next cut piece, as a multiple of the straight distance.
        /// A piece past the limit waits for another haul. Zero is off.
        /// </summary>
        public Double MaxLoadedDetourRatio { get; set; }

        /// <summary>Copies the tuning the caller can still set.</summary>
        /// <returns>A new options object with the same values.</returns>
        internal HaulOptimizationOptions Clone() => new HaulOptimizationOptions
        {
            RouteReorderWindow = RouteReorderWindow,
            EnableEarlyFullStripBanding = EnableEarlyFullStripBanding,
            OptimizeRouteOrderByDistance = OptimizeRouteOrderByDistance,
            ClusterModeLoadFraction = ClusterModeLoadFraction,
            PackingMinLoadPct = PackingMinLoadPct,
            MultiPassReachFt = MultiPassReachFt,
            BulkMaxDepthPerPassFt = BulkMaxDepthPerPassFt,
            MaxFragmentsPerTrip = MaxFragmentsPerTrip,
            MaxCleanupSweeps = MaxCleanupSweeps,
            ScaleCostBaseline = ScaleCostBaseline,
            LateCostRatio = LateCostRatio,
            StopHaulingBcyPerAcre = StopHaulingBcyPerAcre,
            DeepSpotMm = DeepSpotMm,
            FinishDragPass = FinishDragPass,
            MaxLoadedDetourRatio = MaxLoadedDetourRatio,
        };
    }
}

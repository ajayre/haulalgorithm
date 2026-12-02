namespace HaulBuilder
{
    /// <summary>
    /// Defaults of settings that left the public options.
    /// Each value is the default the measured plans were built with.
    /// Callers cannot change them. The plan stays the one those defaults produce.
    /// </summary>
    internal static class HaulSettingConstants
    {
        /// <summary>Heading change, in degrees, counted as a waypoint turn.</summary>
        public const Double WaypointTurnThresholdDeg = Constants.DEFAULT_TURN_THRESHOLD_DEG;

        /// <summary>Gap, in turning radii, that is still a short joint.</summary>
        public const Double ShortJointRadii = 4.0;

        /// <summary>How much longer than the shortest connector still counts as a tie, as a fraction.</summary>
        public const Double ConnectorTieFraction = 0.02;

        /// <summary>How much longer than the shortest connector still counts as a tie, in turning radii.</summary>
        public const Double ConnectorTieRadii = 0.5;

        /// <summary>Heading change, in degrees, below which a short joint may steer straight across.</summary>
        public const Double SteerHeadingDeg = 30.0;

        /// <summary>Cut lines, and spread lines, one correcting trip keeps.</summary>
        public const Int32 MaxCorrectingLines = 3;

        /// <summary>Connector length divided by productive length, above which a correcting trip may merge.</summary>
        public const Double LeftoverRatio = 10.0;

        /// <summary>How close, in turning radii, a later route must pass to take a leftover fragment.</summary>
        public const Double MergeRouteRadii = 2.0;

        /// <summary>End-fragment length, in turning radii, that is short enough to defer.</summary>
        public const Double EndFragmentSpanRadii = 1.0;

        /// <summary>Gap, in turning radii, past the next fragment that defers a short end.</summary>
        public const Double EndFragmentGapRadii = 4.0;

        /// <summary>Lane length, in turning radii, below which a cut or spread does not separate connectors.</summary>
        public const Double NearEmptyRadii = 0.5;

        /// <summary>Lane volume, as a fraction of the bowl, below which a cut or spread does not separate connectors.</summary>
        public const Double NearEmptyBowlFraction = 0.01;

        /// <summary>Arc speed in miles per hour. Straights keep the haul clock.</summary>
        public const Double ArcSpeedMph = TripGuidance.TURN_SPEED_MPH;

        /// <summary>Speed of a grade lane in miles per hour.</summary>
        public const Double GradeLaneSpeedMph = Constants.DEFAULT_FILL_SPEED_MPH;

        /// <summary>Capacity-flexible route consolidation stays on. A ribbon plan keeps its passes.</summary>
        public const Boolean EnableRouteConsolidation = true;

        /// <summary>Maximum routes pooled in one consolidation transaction.</summary>
        public const Int32 RouteConsolidationGroupSize = 8;

        /// <summary>Maximum cycles removed by consolidation.</summary>
        public const Int32 RouteConsolidationMaximumCycles = 50;

        /// <summary>Equal-load fill-pair refinement rounds. A ribbon plan keeps the passes the search built.</summary>
        public const Int32 PairRefinementRounds = 8;

        /// <summary>Routes compared when the cost selection may leave the flow ribbon. The count is not a mean.</summary>
        public const Int32 ClusterModeAverageWindow = 3;

        /// <summary>Deepest scrap, in millimetres, the land plane may take. Zero on the old option meant this same value.</summary>
        public const Double LandPlaneMaxMoveMm = SmallLoadRules.DEFAULT_LAND_PLANE_MAX_MOVE_MM;

        /// <summary>Pixels across one grid cell in the plan images.</summary>
        public const Int32 PixelsPerCell = Constants.DEFAULT_PIXELS_PER_BIN;

        /// <summary>Cells between flow arrows. Zero would draw an arrow on every cell.</summary>
        public const Int32 FlowArrowStrideCells = 2;

        /// <summary>Zones the random-route images are drawn from.</summary>
        public const Int32 ZoneCount = 8;

        /// <summary>Completed routes between animation frames.</summary>
        public const Int32 AnimationStride = 10;

        /// <summary>Animation pixels per grid cell.</summary>
        public const Int32 AnimationPixelsPerCell = 8;

        /// <summary>Seed for zones and random renders.</summary>
        public const Int32 RandomSeed = Constants.DEFAULT_SEED;
    }
}

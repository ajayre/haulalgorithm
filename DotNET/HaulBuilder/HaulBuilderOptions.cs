namespace HaulBuilder
{
    /// <summary>
    /// User-facing inputs for the production haul planner. Flow-ribbon haul
    /// selection and production guidance are always used unless
    /// <see cref="SkipGuidance"/> requests a fast plan-only preview. This type
    /// does not expose the retired greedy allocation mode. Dubins path rules
    /// live on <see cref="Guidance"/>.
    /// </summary>
    public sealed class HaulBuilderOptions
    {
        /// <summary>Initializes production options with measured defaults.</summary>
        public HaulBuilderOptions()
        {
            AgdPath = String.Empty;
            GridSizeFt = Constants.DEFAULT_GRID_SIZE_FT;
            ToleranceMm = Constants.DEFAULT_TOLERANCE_MM;
            ScraperCapacityLcy = Constants.DEFAULT_SCRAPER_CAPACITY_LCY;
            SwellFactor = Constants.DEFAULT_SWELL_FACTOR;
            CutFillRatio = Constants.DEFAULT_COMPACTION;
            MaxDepthMm = Constants.DEFAULT_MAX_DEPTH_MM;
            BladeWidthMm = Constants.DEFAULT_BLADE_WIDTH_MM;
            FieldEfficiency = Constants.DEFAULT_FIELD_EFFICIENCY;
            CutSpeedMph = Constants.DEFAULT_CUT_SPEED_MPH;
            LoadedTravelSpeedMph = Constants.DEFAULT_LOADED_TRAVEL_SPEED_MPH;
            FillSpeedMph = Constants.DEFAULT_FILL_SPEED_MPH;
            UnloadedTravelSpeedMph = Constants.DEFAULT_UNLOADED_TRAVEL_SPEED_MPH;
            AccelerationTimeS = Constants.DEFAULT_ACCELERATION_TIME_S;
            DecelerationTimeS = Constants.DEFAULT_DECELERATION_TIME_S;
            PixelsPerCell = Constants.DEFAULT_PIXELS_PER_BIN;
            FlowArrowStrideCells = 2;
            ZoneCount = 8;
            TurnSpeedMph = Constants.DEFAULT_TURN_SPEED_MPH;
            GradeSpeedMph = Constants.DEFAULT_GRADE_SPEED_MPH;
            MinimumTurningDiameterFt = Constants.DEFAULT_TURNING_CIRCLE_FT;
            EquipmentLengthFt = Constants.DEFAULT_EQUIPMENT_LENGTH_FT;
            WaypointTurnThresholdDeg = Constants.DEFAULT_TURN_THRESHOLD_DEG;
            AnimationStride = 10;
            AnimationPixelsPerCell = 8;
            AnimationMode = "cutfill";
            PivotCenter = null;
            PivotWheelbaseFt = Constants.DEFAULT_PIVOT_WHEELBASE_FT;
            PivotClearanceFt = Constants.DEFAULT_PIVOT_CLEARANCE_FT;
            PivotMoveCost = 25.0;
            PivotMode = "cutfill";
            PivotPixelsPerCell = 6;
            PivotAnimationStride = 15;
            EquipmentWidthFt = 14.0;
            Optimization = new HaulOptimizationOptions();
            Guidance = new GuidanceOptions();
            Ponding = new PondingOptions();
            Diesel = new DieselOptions();
            ExcludePolygonSpecs = new List<String>();
            RoadNrcsMinRoadbedFt = 14.0;
            RoadMinLanes = 2;
            RoadHeightFt = 1.0;
            RoadSideSlope = 3.0;
            RoadCrossSlopePct = 2.0;
            RoadMaxGradePct = 8.0;
            PadDesignTurnRadiusFt = 42.0;
            PadClearanceFt = 3.0;
            PadExclusionRadiusFt = 10.0;
            PadSlopeAwayPct = 1.5;
            PadSideSlope = 3.0;
            BladeShapingHoursPerFt = 0.0;
            BladeShapingHoursPerPad = 0.0;
            RoadMinTripLoadPct = 0.15;
            RoadBladeMoveMaxFt = 100.0;
            ReserveMaxDepthFt = 0.2;
            Roads = new List<RoadCentreline>();
            WellPads = new List<WellPad>();
            RandomSeed = Constants.DEFAULT_SEED;
            DebugTracePath = String.Empty;
            // Existing callers keep the guidance CSV and the minimum-length rule.
            IncludeGuidanceCsv = true;
            EnableMinimumWorkLength = true;
        }

        /// <summary>Gets or sets the required AGD input file path.</summary>
        public String AgdPath { get; set; }

        /// <summary>Gets or sets grid spacing in feet.</summary>
        public Double GridSizeFt { get; set; }

        /// <summary>Gets or sets finishing tolerance in millimetres.</summary>
        public Double ToleranceMm { get; set; }

        /// <summary>
        /// Options the caller assigned. The profile does not replace these.
        /// The constructor leaves this empty, so a new options object is all profile.
        /// </summary>
        private ProfileOptionMarks _ExplicitProfileOptions;

        /// <summary>
        /// Gets or sets the preset that fills profile options the caller did not assign.
        /// <see cref="PlanProfile.Finish"/> is the default and matches today's plan.
        /// </summary>
        public PlanProfile PlanProfile { get; set; }

        /// <summary>
        /// Gets or sets the grade band in millimetres.
        /// Zero is off: a cell is scraper work under the existing <see cref="ToleranceMm"/>.
        /// Above zero, a cell is done when its remaining cut or fill is within this band.
        /// Road cells keep <see cref="ToleranceMm"/> either way.
        /// Assigning this, including zero, keeps the profile from replacing it.
        /// </summary>
        public Double GradeToleranceMm
        {
            get
            {
                return _GradeToleranceMm;
            }

            set
            {
                _GradeToleranceMm = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.GradeToleranceMm;
            }
        }

        /// <summary>Grade band assigned by the caller, or the profile when the caller did not assign it.</summary>
        private Double _GradeToleranceMm;

        /// <summary>
        /// Gets or sets the publish floor, as a fraction of the bowl.
        /// Zero is off: every haul is published, including the existing top-up packing.
        /// Above zero, a haul whose load is below this share is not published and its cells stay on the grid.
        /// This is not <see cref="HaulOptimizationOptions.MinTripLoadPct"/>, which only decides when a short trip is topped up.
        /// Assigning this, including zero, keeps the profile from replacing it.
        /// </summary>
        public Double MinTripLoadPct
        {
            get
            {
                return _MinTripLoadPct;
            }

            set
            {
                _MinTripLoadPct = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.MinTripLoadPct;
            }
        }

        /// <summary>Publish floor assigned by the caller, or the profile when the caller did not assign it.</summary>
        private Double _MinTripLoadPct;

        /// <summary>
        /// Gets or sets whether leftover scraper-depth cells are packed into hauls after the floor.
        /// Off leaves that soil as residue. On publishes a haul only when it meets <see cref="MinTripLoadPct"/>.
        /// Assigning this keeps the profile from replacing it.
        /// </summary>
        public Boolean ResidueSweep
        {
            get
            {
                return _ResidueSweep;
            }

            set
            {
                _ResidueSweep = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.ResidueSweep;
            }
        }

        /// <summary>Residue sweep assigned by the caller, or the profile when the caller did not assign it.</summary>
        private Boolean _ResidueSweep;

        /// <summary>
        /// Gets or sets the most blade-up, in metres, a haul may drive between detached cut pieces while the bowl is growing.
        /// Zero is off: every piece that today's search would add is still added. A haul is never split after it is built.
        /// Assigning this, including zero, keeps the profile from replacing it.
        /// </summary>
        public Double MaxBladeUpTransitM
        {
            get
            {
                return _MaxBladeUpTransitM;
            }

            set
            {
                _MaxBladeUpTransitM = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.MaxBladeUpTransitM;
            }
        }

        /// <summary>Blade-up cap assigned by the caller, or the profile when the caller did not assign it.</summary>
        private Double _MaxBladeUpTransitM;

        /// <summary>
        /// Gets or sets the compatibility name for the two lineup lengths.
        /// <see cref="HaulBuilder.LineupMode.Current"/> is the equipment length at both ends.
        /// <see cref="HaulBuilder.LineupMode.Join1m"/> is 1 m in and no exit straight.
        /// An explicit <see cref="EntryLineupFt"/> or <see cref="ExitStraightFt"/> wins over this.
        /// Assigning this keeps the profile from replacing the lengths.
        /// </summary>
        public LineupMode LineupMode
        {
            get
            {
                return _LineupMode;
            }

            set
            {
                _LineupMode = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.LineupMode;
            }
        }

        /// <summary>Lineup mode assigned by the caller. The profile does not assign it.</summary>
        private LineupMode _LineupMode;

        /// <summary>
        /// Gets or sets the straight driven on the run's line before the blade drops, in feet.
        /// Null means <see cref="EquipmentLengthFt"/>. The shortest accepted value is 3.28 ft (1 m).
        /// Cut, fill, and grade runs use this. Assigning this, including a later null, keeps the profile and the mode from replacing it.
        /// </summary>
        public Double? EntryLineupFt
        {
            get
            {
                return _EntryLineupFt;
            }

            set
            {
                _EntryLineupFt = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.EntryLineupFt;
            }
        }

        /// <summary>Entry length assigned by the caller, or stored by the profile without that mark.</summary>
        private Double? _EntryLineupFt;

        /// <summary>
        /// Gets or sets the straight driven after the blade lifts, before the turn, in feet.
        /// Null means <see cref="EquipmentLengthFt"/>. Zero draws no exit straight. A negative value is rejected.
        /// Assigning this, including a later null, keeps the profile and the mode from replacing it.
        /// </summary>
        public Double? ExitStraightFt
        {
            get
            {
                return _ExitStraightFt;
            }

            set
            {
                _ExitStraightFt = value;
                _ExplicitProfileOptions |= ProfileOptionMarks.ExitStraightFt;
            }
        }

        /// <summary>Exit length assigned by the caller, or stored by the profile without that mark.</summary>
        private Double? _ExitStraightFt;

        /// <summary>
        /// Stores the profile's entry length without marking it as the caller's choice.
        /// </summary>
        /// <param name="Feet">Entry straight in feet. One metre for Intermediate.</param>
        internal void SetEntryLineupFromProfile
            (
            Double Feet
            )
        {
            _EntryLineupFt = Feet;
        }

        /// <summary>
        /// Stores the profile's exit length without marking it as the caller's choice.
        /// </summary>
        /// <param name="Feet">Exit straight in feet. Zero for Intermediate.</param>
        internal void SetExitStraightFromProfile
            (
            Double Feet
            )
        {
            _ExitStraightFt = Feet;
        }

        /// <summary>
        /// Where the profile options came from after the preset was applied.
        /// Null until <see cref="PlanProfilePresets.Apply"/> runs. The planner does not read it.
        /// </summary>
        internal ProfileSources? ProfileSources { get; set; }

        /// <summary>
        /// True when the caller assigned this profile option.
        /// </summary>
        /// <param name="Mark">One profile option.</param>
        /// <returns>True when that property was assigned.</returns>
        internal Boolean ProfileOptionWasSet
            (
            ProfileOptionMarks Mark
            )
        {
            return (_ExplicitProfileOptions & Mark) == Mark;
        }

        /// <summary>
        /// Copies which profile options the caller assigned.
        /// The clone's setters mark every copied value as assigned. This puts the caller's marks back.
        /// </summary>
        /// <param name="Source">Options the caller built.</param>
        internal void CopyExplicitProfileOptionsFrom
            (
            HaulBuilderOptions Source
            )
        {
            _ExplicitProfileOptions = Source._ExplicitProfileOptions;
        }

        /// <summary>Gets or sets scraper capacity in loose cubic yards.</summary>
        public Double ScraperCapacityLcy { get; set; }

        /// <summary>Gets or sets the LCY/BCY swell factor.</summary>
        public Double SwellFactor { get; set; }

        /// <summary>Gets or sets bank cut required per bank fill.</summary>
        public Double CutFillRatio { get; set; }

        /// <summary>Gets or sets maximum cut or fill depth per cycle in millimetres.</summary>
        public Double MaxDepthMm { get; set; }

        /// <summary>Gets or sets blade width in millimetres.</summary>
        public Double BladeWidthMm { get; set; }

        /// <summary>Gets or sets operational availability in [0, 1].</summary>
        public Double FieldEfficiency { get; set; }

        /// <summary>Gets or sets cut speed in miles per hour.</summary>
        public Double CutSpeedMph { get; set; }

        /// <summary>Gets or sets loaded travel speed in miles per hour.</summary>
        public Double LoadedTravelSpeedMph { get; set; }

        /// <summary>Gets or sets fill speed in miles per hour.</summary>
        public Double FillSpeedMph { get; set; }

        /// <summary>Gets or sets unloaded travel speed in miles per hour.</summary>
        public Double UnloadedTravelSpeedMph { get; set; }

        /// <summary>Gets or sets acceleration time in seconds.</summary>
        public Double AccelerationTimeS { get; set; }

        /// <summary>Gets or sets deceleration time in seconds.</summary>
        public Double DecelerationTimeS { get; set; }

        /// <summary>Gets or sets pixels per grid cell for static maps.</summary>
        public Int32 PixelsPerCell { get; set; }

        /// <summary>Gets or sets flow-arrow spacing in cells; zero disables arrows.</summary>
        public Int32 FlowArrowStrideCells { get; set; }

        /// <summary>Gets or sets coarse operational zone count; zero disables zones.</summary>
        public Int32 ZoneCount { get; set; }

        /// <summary>Gets or sets whether cut/fill pair CSV text is included.</summary>
        public Boolean IncludeCutFillPairCsv { get; set; }

        /// <summary>Gets or sets whether a cut/fill pair PNG is included.</summary>
        public Boolean IncludeCutFillPairPng { get; set; }

        /// <summary>Gets or sets whether a full guidance PNG is included.</summary>
        public Boolean IncludeGuidancePng { get; set; }

        /// <summary>
        /// Gets or sets whether the <c>guidance</c> entry of
        /// <see cref="HaulBuilderResult.CsvTextByName"/> is built.
        /// Waypoints in <see cref="HaulBuilderResult.GuidancePoints"/> are unchanged.
        /// </summary>
        public Boolean IncludeGuidanceCsv { get; set; }

        /// <summary>
        /// Gets or sets turn speed in miles per hour for route order and the
        /// production guidance planner. Dubins arcs use
        /// <see cref="GuidanceOptions.ArcSpeedMph"/>.
        /// </summary>
        public Double TurnSpeedMph { get; set; }

        /// <summary>
        /// Gets or sets grade-return speed in miles per hour for the production
        /// guidance planner. A Dubins grade lane uses
        /// <see cref="GuidanceOptions.GradeLaneSpeedMph"/>.
        /// </summary>
        public Double GradeSpeedMph { get; set; }

        /// <summary>Gets or sets minimum tractor turning diameter in feet.</summary>
        public Double MinimumTurningDiameterFt { get; set; }

        /// <summary>Gets or sets tractor and scraper overall length in feet.</summary>
        public Double EquipmentLengthFt { get; set; }

        /// <summary>
        /// Gets or sets the minimum blade-down cut/fill run length in feet.
        /// Zero means half of <see cref="EquipmentLengthFt"/>.
        /// Shorter coverage runs are omitted from automatic guidance and deferred.
        /// Ignored when <see cref="EnableMinimumWorkLength"/> is false.
        /// </summary>
        public Double MinimumWorkLengthFt { get; set; }

        /// <summary>
        /// Gets or sets whether a minimum blade-down run length is applied.
        /// When false, every coverage run is kept, however short, and
        /// <see cref="MinimumWorkLengthFt"/> is ignored.
        /// </summary>
        public Boolean EnableMinimumWorkLength { get; set; }

        /// <summary>Gets or sets the waypoint heading-change threshold counted as a turn.</summary>
        public Double WaypointTurnThresholdDeg { get; set; }

        /// <summary>
        /// Resolves the effective minimum blade-down work length in feet.
        /// </summary>
        /// <returns>Configured override, or half the equipment length when unset.</returns>
        public Double ResolveMinimumWorkLengthFt
            (
            )
        {
            if (!EnableMinimumWorkLength)
            {
                // Zero is the value the coverage planner treats as "keep every run".
                return 0.0;
            }
            if (MinimumWorkLengthFt > 0.0)
            {
                return MinimumWorkLengthFt;
            }
            return EquipmentLengthFt * Constants.HALF_SCALE;
        }

        /// <summary>
        /// Makes an independent copy of every option, option group, and list.
        /// </summary>
        /// <returns>A new options object with equal values and no shared lists.</returns>
        public HaulBuilderOptions Clone
            (
            )
        {
            // One copy routine for the engine and for callers, so a new option
            // cannot be copied by one and forgotten by the other.
            return HaulBuilderEngine.CloneOptions(this);
        }

        /// <summary>
        /// Resolves the effective minimum blade-down work length in metres.
        /// </summary>
        /// <returns>Minimum work length used by coverage planning.</returns>
        public Double ResolveMinimumWorkLengthM
            (
            )
        {
            return ResolveMinimumWorkLengthFt() * Constants.FEET_TO_METERS;
        }

        /// <summary>Gets or sets whether leveling animation GIF bytes are included.</summary>
        public Boolean IncludeAnimationGif { get; set; }

        /// <summary>Gets or sets whether leveling animation frame PNGs are included.</summary>
        public Boolean IncludeAnimationFrames { get; set; }

        /// <summary>Gets or sets the number of completed routes between animation frames.</summary>
        public Int32 AnimationStride { get; set; }

        /// <summary>Gets or sets animation pixels per grid cell.</summary>
        public Int32 AnimationPixelsPerCell { get; set; }

        /// <summary>Gets or sets animation mode: <c>cutfill</c> or <c>topology</c>.</summary>
        public String AnimationMode { get; set; }

        /// <summary>Gets or sets whether center-pivot scheduling is enabled.</summary>
        public Boolean EnablePivot { get; set; }

        /// <summary>Gets or sets an optional explicit pivot center as <c>lat,lon</c>.</summary>
        public String? PivotCenter { get; set; }

        /// <summary>Gets or sets pivot arm wheelbase in feet.</summary>
        public Double PivotWheelbaseFt { get; set; }

        /// <summary>Gets or sets extra pivot arm clearance per side in feet.</summary>
        public Double PivotClearanceFt { get; set; }

        /// <summary>
        /// Gets or sets pivot reposition cost after guidance conflicts have been
        /// minimized. Guidance clearance always has priority.
        /// </summary>
        public Double PivotMoveCost { get; set; }

        /// <summary>Gets or sets pivot render mode: <c>cutfill</c> or <c>topology</c>.</summary>
        public String PivotMode { get; set; }

        /// <summary>Gets or sets pivot render pixels per grid cell.</summary>
        public Int32 PivotPixelsPerCell { get; set; }

        /// <summary>Gets or sets whether pivot animation GIF bytes are included.</summary>
        public Boolean IncludePivotAnimationGif { get; set; }

        /// <summary>Gets or sets whether pivot animation frame PNGs are included.</summary>
        public Boolean IncludePivotAnimationFrames { get; set; }

        /// <summary>Gets or sets pass stride for pivot animation.</summary>
        public Int32 PivotAnimationStride { get; set; }

        /// <summary>Gets or sets machine width in feet for obstacle buffering.</summary>
        public Double EquipmentWidthFt { get; set; }

        /// <summary>Gets current optimizer tuning. Production defaults are measured.</summary>
        public HaulOptimizationOptions Optimization { get; }

        /// <summary>
        /// Gets the Dubins guidance rules. <see cref="TripGuidance"/> reads them.
        /// The defaults are the rules the measured guidance was built with.
        /// </summary>
        public GuidanceOptions Guidance { get; }

        /// <summary>Gets ponding-aware audit and sequencing options.</summary>
        public PondingOptions Ponding { get; }

        /// <summary>
        /// Gets tractor and diesel-price inputs. Leave them unset to skip the
        /// fuel estimate. Load-factor defaults are not on this object.
        /// </summary>
        public DieselOptions Diesel { get; }

        /// <summary>Gets exclusion polygons as <c>lat,lon;lat,lon;...</c>.</summary>
        public List<String> ExcludePolygonSpecs { get; }

        /// <summary>Gets or sets the NRCS 560 minimum roadbed in feet. State value; Arkansas is still to be confirmed.</summary>
        public Double RoadNrcsMinRoadbedFt { get; set; }

        /// <summary>Gets or sets the minimum number of blade-width lanes.</summary>
        public Int32 RoadMinLanes { get; set; }

        /// <summary>Gets or sets the shoulder height above the final field design, in feet. The crown adds the cross slope times half the top width at the centreline. A pad uses this as the height at the well.</summary>
        public Double RoadHeightFt { get; set; }

        /// <summary>Gets or sets the road side slope, horizontal over vertical.</summary>
        public Double RoadSideSlope { get; set; }

        /// <summary>Gets or sets the crown slope on each side of the centreline, in percent.</summary>
        public Double RoadCrossSlopePct { get; set; }

        /// <summary>Gets or sets the centreline grade that raises a warning, in percent.</summary>
        public Double RoadMaxGradePct { get; set; }

        /// <summary>Gets or sets the design-vehicle turn radius for a pad, in feet. Utility bucket truck, AASHTO SU-30 class.</summary>
        public Double PadDesignTurnRadiusFt { get; set; }

        /// <summary>Gets or sets the clearance added to the design-vehicle turn radius, in feet.</summary>
        public Double PadClearanceFt { get; set; }

        /// <summary>Gets or sets the radius around the well casing that pans do not enter, in feet.</summary>
        public Double PadExclusionRadiusFt { get; set; }

        /// <summary>Gets or sets the pad slope away from the well, in percent.</summary>
        public Double PadSlopeAwayPct { get; set; }

        /// <summary>Gets or sets the pad side slope, horizontal over vertical.</summary>
        public Double PadSideSlope { get; set; }

        /// <summary>Gets or sets blade-shaping hours per foot of road centreline. Zero until a measured rate is known.</summary>
        public Double BladeShapingHoursPerFt { get; set; }

        /// <summary>Gets or sets blade-shaping hours per well pad. Zero until a measured rate is known.</summary>
        public Double BladeShapingHoursPerPad { get; set; }

        /// <summary>
        /// Gets or sets the smallest road-stage load, as a fraction of the bowl, that is still a pan trip.
        /// A lighter trip is merged into a same-heading trip with room, or handed to the blade.
        /// </summary>
        public Double RoadMinTripLoadPct { get; set; }

        /// <summary>
        /// Gets or sets how far the blade may push soil along the bank, in feet, when a road trip is too light for the pan.
        /// </summary>
        public Double RoadBladeMoveMaxFt { get; set; }

        /// <summary>
        /// Gets or sets the deepest field cut held back for the road stage, in feet.
        /// Each borrowed cell keeps the rest of its cut, so it stays a flow-field source.
        /// </summary>
        public Double ReserveMaxDepthFt { get; set; }

        /// <summary>Gets the access-road centrelines. Each road may override the road defaults.</summary>
        public List<RoadCentreline> Roads { get; }

        /// <summary>Gets the well-pad centres. Each pad may override the pad defaults.</summary>
        public List<WellPad> WellPads { get; }

        /// <summary>Gets or sets whether only field parsing, balance, flow, and map rendering run.</summary>
        public Boolean SkipHaulPlan { get; set; }

        /// <summary>
        /// Gets or sets whether exact production guidance is omitted after haul
        /// planning, routing, and optional ponding. Pair maps, zone sequencing,
        /// and productivity metrics still run; metrics fall back to
        /// <see cref="TimeModel"/> estimates until guidance is built.
        /// </summary>
        public Boolean SkipGuidance { get; set; }

        /// <summary>Gets or sets random individual route image count; zero disables it.</summary>
        public Int32 RandomRouteImageCount { get; set; }

        /// <summary>
        /// Gets or sets how many consecutive route PNGs to emit from route 1
        /// through route N, each showing one route's cut/fill guidance geometry.
        /// Zero disables sequential route renders.
        /// </summary>
        public Int32 RouteGuidanceImageCount { get; set; }

        /// <summary>
        /// Gets or sets how many random PNGs to emit, each showing three
        /// consecutive routes with cut runs in red and fill runs in blue.
        /// Zero disables triplet renders.
        /// </summary>
        public Int32 RandomRouteTripletCount { get; set; }

        /// <summary>Gets or sets the deterministic seed for zones and random renders.</summary>
        public Int32 RandomSeed { get; set; }

        /// <summary>
        /// Gets or sets whether this run writes a debug trace text file.
        /// Off by default. When on, <see cref="DebugTracePath"/> is the file to write,
        /// and the run fails before planning if that path is missing or not a file path.
        /// </summary>
        public Boolean EnableDebugTrace { get; set; }

        /// <summary>
        /// Gets or sets the debug trace file, including the directory and the file name.
        /// Used only when <see cref="EnableDebugTrace"/> is true. The parent folder is created
        /// if it does not exist. An empty path is rejected when the trace is on.
        /// </summary>
        public String DebugTracePath { get; set; } = String.Empty;

        /// <summary>
        /// Gets or sets an optional AGD path for the planned end surface.
        /// Empty means the run does not write that file. The planner does not read it.
        /// The file is written when the run leaves, including a run that throws after the hauls exist,
        /// so the surface those hauls reached is not discarded with the exception.
        /// </summary>
        public String PredictedSurfaceAgdPath { get; set; } = String.Empty;
    }
}

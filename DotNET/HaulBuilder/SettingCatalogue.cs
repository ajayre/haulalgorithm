namespace HaulBuilder
{
    /// <summary>
    /// Whether a setting is chosen for each job or kept with the rig and the shop.
    /// </summary>
    public enum SettingRank
    {
        /// <summary>Changed per job.</summary>
        Primary = 0,

        /// <summary>Set once and left alone on a normal job.</summary>
        Secondary = 1,
    }

    /// <summary>
    /// The group a setting belongs to in the trace and in a future settings dialog.
    /// </summary>
    public enum SettingGroup
    {
        /// <summary>What this job is trying to finish.</summary>
        Plan = 0,

        /// <summary>The field and the design surface.</summary>
        Field = 1,

        /// <summary>The scraper and how it drives.</summary>
        Machine = 2,

        /// <summary>Fuel rate, price, and the pull model.</summary>
        Diesel = 3,

        /// <summary>Search and route-order tuning that still changes the plan.</summary>
        AdvancedOptimisation = 4,

        /// <summary>Roads, pads, and the soil reserved for them.</summary>
        RoadsAndPads = 5,

        /// <summary>Images, CSV, and animation switches.</summary>
        OutputAndImages = 6,

        /// <summary>Run switches and the debug trace.</summary>
        Debug = 7,

        /// <summary>Center-pivot scheduling. Unchanged by the settings cut.</summary>
        Pivot = 8,

        /// <summary>Ponding audit and sequencing. Unchanged by the settings cut.</summary>
        Ponding = 9,
    }

    /// <summary>
    /// One public haul setting, for a dialog and for the grouped trace.
    /// </summary>
    public sealed class SettingCatalogueEntry
    {
        /// <summary>
        /// Initializes one catalogue row.
        /// </summary>
        /// <param name="Name">Property path. A nested setting is <c>Group.Name</c>.</param>
        /// <param name="Group">Dialog and trace group.</param>
        /// <param name="Rank">Primary on a job, or secondary.</param>
        /// <param name="Units">Unit word, or empty when the value is a switch or a name.</param>
        /// <param name="Description">One line a user can read.</param>
        public SettingCatalogueEntry
            (
            String Name,
            SettingGroup Group,
            SettingRank Rank,
            String Units,
            String Description
            )
        {
            this.Name = Name;
            this.Group = Group;
            this.Rank = Rank;
            this.Units = Units;
            this.Description = Description;
        }

        /// <summary>Gets the property path.</summary>
        public String Name { get; }

        /// <summary>Gets the group.</summary>
        public SettingGroup Group { get; }

        /// <summary>Gets whether this is a per-job choice.</summary>
        public SettingRank Rank { get; }

        /// <summary>Gets the unit word. Empty when there is no unit.</summary>
        public String Units { get; }

        /// <summary>Gets the one-line description.</summary>
        public String Description { get; }
    }

    /// <summary>
    /// Every public haul setting, once, in trace order.
    /// Designer can read this later to build its dialog. Pivot and ponding stay as they are.
    /// </summary>
    public static class SettingCatalogue
    {
        /// <summary>The public settings, in the order the trace prints them.</summary>
        public static readonly IReadOnlyList<SettingCatalogueEntry> Entries = new SettingCatalogueEntry[]
        {
            Row("PlanProfile", SettingGroup.Plan, SettingRank.Primary, "", "Finish or Intermediate."),
            Row("GradeToleranceMm", SettingGroup.Plan, SettingRank.Primary, "mm", "Grade band. Zero uses the finish tolerance on field cells."),
            Row("MinTripLoadPct", SettingGroup.Plan, SettingRank.Primary, "fraction of bowl", "Publish floor. Zero publishes every haul."),
            Row("ResidueSweep", SettingGroup.Plan, SettingRank.Primary, "", "Pack leftover cells that are still inside scraper depth."),
            Row("MaxBladeUpTransitM", SettingGroup.Plan, SettingRank.Primary, "m", "Longest blade-up hop. Zero is unlimited."),
            Row("AllowLeaveField", SettingGroup.Plan, SettingRank.Primary, "", "Shorter path may leave the field."),

            Row("GridSizeFt", SettingGroup.Field, SettingRank.Primary, "ft", "Grid spacing."),
            Row("ToleranceMm", SettingGroup.Field, SettingRank.Primary, "mm", "Finish tolerance. Road cells always use this."),
            Row("AgdPath", SettingGroup.Field, SettingRank.Secondary, "", "AGD surface for this job."),
            Row("ExcludePolygonSpecs", SettingGroup.Field, SettingRank.Secondary, "", "Polygons the machine stays out of."),

            Row("ScraperCapacityLcy", SettingGroup.Machine, SettingRank.Secondary, "LCY", "Bowl capacity."),
            Row("SwellFactor", SettingGroup.Machine, SettingRank.Secondary, "LCY/BCY", "Swell."),
            Row("CutFillRatio", SettingGroup.Machine, SettingRank.Secondary, "bank cut per bank fill", "Cut to fill ratio."),
            Row("MaxDepthMm", SettingGroup.Machine, SettingRank.Secondary, "mm", "Deepest cut or fill in one pass."),
            Row("BladeWidthMm", SettingGroup.Machine, SettingRank.Secondary, "mm", "Blade width."),
            Row("CutSpeedMph", SettingGroup.Machine, SettingRank.Secondary, "mph", "Cut speed."),
            Row("LoadedTravelSpeedMph", SettingGroup.Machine, SettingRank.Secondary, "mph", "Loaded travel speed."),
            Row("FillSpeedMph", SettingGroup.Machine, SettingRank.Secondary, "mph", "Fill speed. Also the grade-lane speed."),
            Row("UnloadedTravelSpeedMph", SettingGroup.Machine, SettingRank.Secondary, "mph", "Empty return speed."),
            Row("TurnSpeedMph", SettingGroup.Machine, SettingRank.Secondary, "mph", "Speed at maximum steering. Also the Dubins arc speed."),
            Row("GradeSpeedMph", SettingGroup.Machine, SettingRank.Secondary, "mph", "Grade-return speed."),
            Row("AccelerationTimeS", SettingGroup.Machine, SettingRank.Secondary, "s", "Time to reach travel speed."),
            Row("DecelerationTimeS", SettingGroup.Machine, SettingRank.Secondary, "s", "Time to stop from travel speed."),
            Row("MinimumTurningDiameterFt", SettingGroup.Machine, SettingRank.Secondary, "ft", "Minimum turning diameter."),
            Row("EquipmentLengthFt", SettingGroup.Machine, SettingRank.Secondary, "ft", "Tractor and scraper length. An unset lineup uses this."),
            Row("EquipmentWidthFt", SettingGroup.Machine, SettingRank.Secondary, "ft", "Width used to buffer obstacles."),
            Row("EntryLineupFt", SettingGroup.Machine, SettingRank.Secondary, "ft", "Straight before the blade drops. Empty uses the equipment length."),
            Row("ExitStraightFt", SettingGroup.Machine, SettingRank.Secondary, "ft", "Straight after the blade lifts. Empty uses the equipment length."),
            Row("FieldEfficiency", SettingGroup.Machine, SettingRank.Secondary, "fraction", "Scheduled hours are deterministic hours divided by this."),

            Row("Diesel.MaxFuelGalPerHour", SettingGroup.Diesel, SettingRank.Primary, "gal/h", "Fuel burned in an hour at full load."),
            Row("Diesel.PricePerGallon", SettingGroup.Diesel, SettingRank.Primary, "$/gal", "Diesel price."),
            Row("Diesel.MaxDrawbarHp", SettingGroup.Diesel, SettingRank.Secondary, "hp", "Drawbar horsepower. Required before a dollar figure is produced."),
            Row("Diesel.EmptyRigWeightLb", SettingGroup.Diesel, SettingRank.Secondary, "lb", "Empty rig weight. The pull model uses this."),
            Row("Diesel.SoilCondition", SettingGroup.Diesel, SettingRank.Secondary, "", "Firm, tilled, or soft. The pull model uses this."),
            Row("Diesel.RollingResistance", SettingGroup.Diesel, SettingRank.Secondary, "fraction of weight", "Rolling resistance. Empty uses the soil."),
            Row("Diesel.SoilDensityLbPerBcy", SettingGroup.Diesel, SettingRank.Secondary, "lb/BCY", "Soil density. Empty uses 2700."),
            Row("Diesel.LoadFactorLoad", SettingGroup.Diesel, SettingRank.Secondary, "fraction of full load", "Load-phase load factor. Empty uses 1."),
            Row("Diesel.LoadFactorHaul", SettingGroup.Diesel, SettingRank.Secondary, "fraction of full load", "Haul-phase load factor. Empty uses the pull model or the default."),
            Row("Diesel.LoadFactorDump", SettingGroup.Diesel, SettingRank.Secondary, "fraction of full load", "Dump-phase load factor."),
            Row("Diesel.LoadFactorGrade", SettingGroup.Diesel, SettingRank.Secondary, "fraction of full load", "Grade-phase load factor."),
            Row("Diesel.LoadFactorReturn", SettingGroup.Diesel, SettingRank.Secondary, "fraction of full load", "Return-phase load factor."),
            Row("Diesel.ReducedThrottleLoad", SettingGroup.Diesel, SettingRank.Secondary, "", "Part throttle while loading, when the load factor is below 0.70."),
            Row("Diesel.ReducedThrottleHaul", SettingGroup.Diesel, SettingRank.Secondary, "", "Part throttle while hauling."),
            Row("Diesel.ReducedThrottleDump", SettingGroup.Diesel, SettingRank.Secondary, "", "Part throttle while dumping."),
            Row("Diesel.ReducedThrottleGrade", SettingGroup.Diesel, SettingRank.Secondary, "", "Part throttle while grading."),
            Row("Diesel.ReducedThrottleReturn", SettingGroup.Diesel, SettingRank.Secondary, "", "Part throttle on the empty return."),
            Row("Diesel.IdleHours", SettingGroup.Diesel, SettingRank.Secondary, "h", "Hours of idle fuel added to the job."),

            Row("MinimumWorkLengthFt", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "ft", "Shortest blade-down run. Empty is half the equipment length. Zero keeps every run."),
            Row("Optimization.RouteReorderWindow", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "routes", "How far a route may move. Zero turns relocation off."),
            Row("Optimization.EnableEarlyFullStripBanding", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "", "Drive one-strip loads before the field edge."),
            Row("Optimization.OptimizeRouteOrderByDistance", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "", "Pick the next load by metres. Off uses seconds."),
            Row("Optimization.ClusterModeLoadFraction", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "fraction of bowl", "Load below which the search may leave the flow ribbon. Zero stays on the ribbon."),
            Row("Optimization.PackingMinLoadPct", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "fraction of bowl", "Load below which a short trip is topped up. This is not the publish floor."),
            Row("Optimization.MultiPassReachFt", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "ft", "How far a leftover fragment may sit and still join the trip. Zero is twice the turning diameter."),
            Row("Optimization.BulkMaxDepthPerPassFt", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "ft", "Deepest cut in one pass on a deep cell. Zero keeps the grid cap."),
            Row("Optimization.MaxFragmentsPerTrip", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "fragments", "Cut or fill fragments one packed trip may visit."),
            Row("Optimization.MaxCleanupSweeps", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "sweeps", "Leftover headings swept before finishing. Zero sends them all to finishing."),
            Row("Optimization.ScaleCostBaseline", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "", "Fix the haul cost limit from this job's loads. Off waits for 500 flow trips."),
            Row("Optimization.LateCostRatio", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "times median cost", "Guided cost above which a finished haul is left out. Zero is off."),
            Row("Optimization.StopHaulingBcyPerAcre", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "BCY/acre", "Cut outside the band that may be left to finishing. Zero is off."),
            Row("Optimization.DeepSpotMm", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "mm", "Miss that is never left to finishing. Zero is off."),
            Row("Optimization.FinishDragPass", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "", "End the job with one drag coverage, blade at the target."),
            Row("Optimization.MaxLoadedDetourRatio", SettingGroup.AdvancedOptimisation, SettingRank.Secondary, "times straight distance", "Longest loaded drive to the next cut piece. Zero is off."),

            Row("RoadNrcsMinRoadbedFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Minimum roadbed."),
            Row("RoadMinLanes", SettingGroup.RoadsAndPads, SettingRank.Secondary, "lanes", "Minimum blade-width lanes."),
            Row("RoadHeightFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Shoulder height above the finished field."),
            Row("RoadSideSlope", SettingGroup.RoadsAndPads, SettingRank.Secondary, "run:rise", "Road side slope."),
            Row("RoadCrossSlopePct", SettingGroup.RoadsAndPads, SettingRank.Secondary, "%", "Road cross slope."),
            Row("RoadMaxGradePct", SettingGroup.RoadsAndPads, SettingRank.Secondary, "%", "Steepest road grade."),
            Row("PadDesignTurnRadiusFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Pad turn radius."),
            Row("PadClearanceFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Pad clearance."),
            Row("PadExclusionRadiusFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Pad exclusion radius."),
            Row("PadSlopeAwayPct", SettingGroup.RoadsAndPads, SettingRank.Secondary, "%", "Pad slope away from the well."),
            Row("PadSideSlope", SettingGroup.RoadsAndPads, SettingRank.Secondary, "run:rise", "Pad side slope."),
            Row("BladeShapingHoursPerFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "h/ft", "Blade-shaping time along a road."),
            Row("BladeShapingHoursPerPad", SettingGroup.RoadsAndPads, SettingRank.Secondary, "h", "Blade-shaping time on a pad."),
            Row("RoadMinTripLoadPct", SettingGroup.RoadsAndPads, SettingRank.Secondary, "fraction of bowl", "Smallest load hauled while building a road."),
            Row("RoadBladeMoveMaxFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Longest blade move along a road."),
            Row("ReserveMaxDepthFt", SettingGroup.RoadsAndPads, SettingRank.Secondary, "ft", "Soil depth kept back for the road."),
            Row("Roads", SettingGroup.RoadsAndPads, SettingRank.Secondary, "", "Roads placed on this field."),
            Row("WellPads", SettingGroup.RoadsAndPads, SettingRank.Secondary, "", "Well pads placed on this field."),

            Row("IncludeCutFillPairCsv", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Write the cut and fill pair CSV."),
            Row("IncludeCutFillPairPng", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Write the cut and fill pair image."),
            Row("IncludeGuidanceCsv", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Write the guidance CSV."),
            Row("IncludeGuidancePng", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Write the guidance image."),
            Row("IncludeAnimationGif", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Write the leveling animation."),
            Row("IncludeAnimationFrames", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Write the leveling animation frames."),
            Row("AnimationMode", SettingGroup.OutputAndImages, SettingRank.Secondary, "", "Animation colours: cutfill or topology."),

            Row("SkipHaulPlan", SettingGroup.Debug, SettingRank.Secondary, "", "Skip the haul plan."),
            Row("SkipGuidance", SettingGroup.Debug, SettingRank.Secondary, "", "Skip exact guidance and use the time-model hours."),
            Row("EnableDebugTrace", SettingGroup.Debug, SettingRank.Secondary, "", "Write the debug trace."),
            Row("DebugTracePath", SettingGroup.Debug, SettingRank.Secondary, "", "Trace file."),
            Row("PredictedSurfaceAgdPath", SettingGroup.Debug, SettingRank.Secondary, "", "AGD file for the predicted surface."),
            Row("RandomRouteImageCount", SettingGroup.Debug, SettingRank.Secondary, "images", "How many random route images to write."),
            Row("RouteGuidanceImageCount", SettingGroup.Debug, SettingRank.Secondary, "images", "How many route guidance images to write."),
            Row("RandomRouteTripletCount", SettingGroup.Debug, SettingRank.Secondary, "images", "How many random route triplets to write."),

            Row("EnablePivot", SettingGroup.Pivot, SettingRank.Secondary, "", "Schedule around a center pivot."),
            Row("PivotCenter", SettingGroup.Pivot, SettingRank.Secondary, "lat,lon", "Pivot center. Empty finds it on the field."),
            Row("PivotWheelbaseFt", SettingGroup.Pivot, SettingRank.Secondary, "ft", "Pivot arm wheelbase."),
            Row("PivotClearanceFt", SettingGroup.Pivot, SettingRank.Secondary, "ft", "Extra clearance each side of the pivot arm."),
            Row("PivotMoveCost", SettingGroup.Pivot, SettingRank.Secondary, "", "Cost of moving the pivot after guidance conflicts are resolved."),
            Row("PivotMode", SettingGroup.Pivot, SettingRank.Secondary, "", "Pivot image colours: cutfill or topology."),
            Row("PivotPixelsPerCell", SettingGroup.Pivot, SettingRank.Secondary, "pixels", "Pivot image pixels per cell."),
            Row("IncludePivotAnimationGif", SettingGroup.Pivot, SettingRank.Secondary, "", "Write the pivot animation."),
            Row("IncludePivotAnimationFrames", SettingGroup.Pivot, SettingRank.Secondary, "", "Write the pivot animation frames."),
            Row("PivotAnimationStride", SettingGroup.Pivot, SettingRank.Secondary, "passes", "Passes between pivot animation frames."),

            Row("Ponding.Optimize", SettingGroup.Ponding, SettingRank.Secondary, "", "Sequence passes to reduce ponding."),
            Row("Ponding.ObjectiveMode", SettingGroup.Ponding, SettingRank.Secondary, "", "Ponding objective."),
            Row("Ponding.Audit", SettingGroup.Ponding, SettingRank.Secondary, "", "Audit ponding on the finished sequence."),
            Row("Ponding.NoImplicitAudit", SettingGroup.Ponding, SettingRank.Secondary, "", "Do not audit unless Audit is on."),
            Row("Ponding.TargetSpillOutlets", SettingGroup.Ponding, SettingRank.Secondary, "", "Aim standing water at the spill outlets."),
            Row("Ponding.SpillToleranceFt", SettingGroup.Ponding, SettingRank.Secondary, "ft", "How close a spill may sit to the outlet."),
            Row("Ponding.Weight", SettingGroup.Ponding, SettingRank.Secondary, "", "Weight of the ponding objective."),
            Row("Ponding.CheckpointInterval", SettingGroup.Ponding, SettingRank.Secondary, "passes", "Passes between ponding checkpoints."),
            Row("Ponding.WarnDepthFt", SettingGroup.Ponding, SettingRank.Secondary, "ft", "Pond depth that raises a warning."),
            Row("Ponding.WarnVolumeBcy", SettingGroup.Ponding, SettingRank.Secondary, "BCY", "Pond volume that raises a warning."),
            Row("Ponding.DesignRainfallIn", SettingGroup.Ponding, SettingRank.Secondary, "in", "Design rainfall."),
            Row("Ponding.FailOnWarn", SettingGroup.Ponding, SettingRank.Secondary, "", "Fail the run when a ponding warning fires."),
            Row("Ponding.IncludeMap", SettingGroup.Ponding, SettingRank.Secondary, "", "Write the ponding map."),
            Row("Ponding.MapPixelsPerCell", SettingGroup.Ponding, SettingRank.Secondary, "pixels", "Ponding map pixels per cell."),
            Row("Ponding.OutletSpecs", SettingGroup.Ponding, SettingRank.Secondary, "", "Spill outlets."),
            Row("Ponding.OutletPolygonSpecs", SettingGroup.Ponding, SettingRank.Secondary, "", "Spill outlet polygons."),
        };

        /// <summary>
        /// Builds one row.
        /// </summary>
        /// <param name="Name">Property path.</param>
        /// <param name="Group">Trace group.</param>
        /// <param name="Rank">Primary or secondary.</param>
        /// <param name="Units">Unit word.</param>
        /// <param name="Description">One line.</param>
        /// <returns>The row.</returns>
        private static SettingCatalogueEntry Row
            (
            String Name,
            SettingGroup Group,
            SettingRank Rank,
            String Units,
            String Description
            )
        {
            return new SettingCatalogueEntry(Name, Group, Rank, Units, Description);
        }
    }
}

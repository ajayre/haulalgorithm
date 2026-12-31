namespace HaulBuilder
{
    /// <summary>
    /// Everything the planner needs to know about the job, the field, the machine and the fuel.
    /// There are no search or tuning settings.
    /// </summary>
    public sealed class HaulBuilderOptions
    {
        // ---- The job ----

        /// <summary>Gets or sets the AGD survey and design file.</summary>
        public String AgdPath { get; set; } = String.Empty;

        /// <summary>Gets or sets the vertical accuracy of the RTK. Ground closer to the design than this is finished.</summary>
        public Double ToleranceMm { get; set; } = 10.0;

        /// <summary>Gets or sets the yards per acre still to cut at which an operator stops hauling.</summary>
        public Double StopBcyPerAcre { get; set; } = 20.0;

        /// <summary>
        /// Gets or sets the smallest load worth sending the operator for, as a percentage of a full bowl.
        /// Hauling ends when only smaller loads are left, even above the stop point.
        /// </summary>
        public Double SmallestLoadPct { get; set; } = 25.0;

        /// <summary>
        /// Gets or sets how far the machine may drive past the edge of the field, in feet.
        /// Zero keeps it inside, for fields edged with trees or ditches.
        /// </summary>
        public Double LeaveFieldFt { get; set; }

        /// <summary>
        /// Gets areas the machine must never enter. Each is a ring in project metres. The ground inside is left as it is
        /// and is no part of the job. The machine stays half its width outside the ring.
        /// </summary>
        public List<List<(Double X, Double Y)>> KeepOut { get; } = new List<List<(Double X, Double Y)>>();

        /// <summary>
        /// Gets where water can leave the field, in project metres. Each is a line along the field edge, or one point for
        /// a pipe or a gap in a bank. Anywhere else the edge holds water. When there are none, water runs off every edge.
        /// </summary>
        public List<List<(Double X, Double Y)>> FieldExits { get; } = new List<List<(Double X, Double Y)>>();

        /// <summary>Gets the roads to build.</summary>
        public List<RoadCentreline> Roads { get; } = new List<RoadCentreline>();

        /// <summary>Gets or sets the center pivot to work around, or null when there is none.</summary>
        public CenterPivot? Pivot { get; set; }

        /// <summary>Gets the well pads to build.</summary>
        public List<WellPad> WellPads { get; } = new List<WellPad>();

        /// <summary>
        /// Gets or sets the text file to write a debug trace to. Empty writes none.
        /// The plan is the same either way.
        /// </summary>
        public String DebugTracePath { get; set; } = String.Empty;

        // ---- The machine ----

        /// <summary>Gets or sets the bowl capacity in loose cubic yards.</summary>
        public Double ScraperCapacityLcy { get; set; } = 20.0;

        /// <summary>Gets or sets loose yards per bank yard.</summary>
        public Double SwellFactor { get; set; } = 1.3;

        /// <summary>Gets or sets the bank yards of cut needed for one yard of finished fill.</summary>
        public Double CutFillRatio { get; set; } = 1.2;

        /// <summary>Gets or sets the deepest cut or lift in one pass.</summary>
        public Double MaxDepthMm { get; set; } = 61.0;

        /// <summary>
        /// Gets or sets the most a lane may be cut below the ground beside it, or filled above it, while the field is worked.
        /// It keeps the planner from digging one lane into a trench. Two passes are always allowed. Zero sets no limit.
        /// </summary>
        public Double MaxStepMm { get; set; } = 304.8;

        /// <summary>Gets or sets the blade width.</summary>
        public Double BladeWidthMm { get; set; } = 2590.8;

        /// <summary>Gets or sets the tractor and scraper length. The machine drives this far straight into and out of every cut and dump.</summary>
        public Double EquipmentLengthFt { get; set; } = 43.0;

        /// <summary>Gets or sets the machine width, used to stay clear of wells and keep-out areas.</summary>
        public Double EquipmentWidthFt { get; set; } = 14.0;

        /// <summary>Gets or sets the smallest circle the machine can drive.</summary>
        public Double MinimumTurningDiameterFt { get; set; } = 45.0;

        /// <summary>Gets or sets the speed while cutting.</summary>
        public Double CutSpeedMph { get; set; } = 4.0;

        /// <summary>Gets or sets the loaded travel speed.</summary>
        public Double LoadedTravelSpeedMph { get; set; } = 10.0;

        /// <summary>Gets or sets the speed while dumping.</summary>
        public Double FillSpeedMph { get; set; } = 5.0;

        /// <summary>Gets or sets the speed while grading back over a dump.</summary>
        public Double GradeSpeedMph { get; set; } = 8.0;

        /// <summary>Gets or sets the empty travel speed.</summary>
        public Double UnloadedTravelSpeedMph { get; set; } = 13.0;

        /// <summary>Gets or sets the speed while turning.</summary>
        public Double TurnSpeedMph { get; set; } = 4.0;

        /// <summary>Gets or sets the share of the working day spent hauling. Scheduled hours are driving hours divided by this.</summary>
        public Double FieldEfficiency { get; set; } = 0.8;

        // ---- The fuel ----

        /// <summary>Gets or sets the fuel burned in an hour at full load.</summary>
        public Double MaxFuelGalPerHour { get; set; } = 12.5;

        /// <summary>Gets or sets the diesel price in dollars.</summary>
        public Double DieselPricePerGallon { get; set; } = 4.82;

        /// <summary>Gets or sets the engine load while cutting, from 0 to 1.</summary>
        public Double CutEngineLoad { get; set; } = 1.0;

        /// <summary>Gets or sets the engine load while hauling loaded.</summary>
        public Double HaulEngineLoad { get; set; } = 0.60;

        /// <summary>Gets or sets the engine load while dumping.</summary>
        public Double FillEngineLoad { get; set; } = 0.55;

        /// <summary>Gets or sets the engine load while grading.</summary>
        public Double GradeEngineLoad { get; set; } = 0.60;

        /// <summary>Gets or sets the engine load while driving empty.</summary>
        public Double ReturnEngineLoad { get; set; } = 0.35;

        // ---- Road and pad shape. A road or pad may override these. ----

        /// <summary>Gets or sets the narrowest finished roadbed.</summary>
        public Double RoadMinRoadbedFt { get; set; } = 14.0;

        /// <summary>Gets or sets the fewest blade widths in a road.</summary>
        public Int32 RoadMinLanes { get; set; } = 2;

        /// <summary>Gets or sets the shoulder height above the field.</summary>
        public Double RoadHeightFt { get; set; } = 1.0;

        /// <summary>Gets or sets the road side slope, run over rise.</summary>
        public Double RoadSideSlope { get; set; } = 3.0;

        /// <summary>Gets or sets the crown slope.</summary>
        public Double RoadCrossSlopePct { get; set; } = 2.0;

        /// <summary>Gets or sets the turning radius a pad must hold.</summary>
        public Double PadDesignTurnRadiusFt { get; set; } = 42.0;

        /// <summary>Gets or sets the pad clearance outside that radius.</summary>
        public Double PadClearanceFt { get; set; } = 3.0;

        /// <summary>Gets or sets the distance the machine keeps from the well casing.</summary>
        public Double PadExclusionRadiusFt { get; set; } = 10.0;

        /// <summary>Gets or sets the pad slope away from the well.</summary>
        public Double PadSlopeAwayPct { get; set; } = 1.5;

        /// <summary>Gets or sets the pad side slope, run over rise.</summary>
        public Double PadSideSlope { get; set; } = 3.0;

        /// <summary>Throws when a value cannot describe a real machine or job.</summary>
        internal void Validate()
        {
            Positive(ToleranceMm, nameof(ToleranceMm));
            Positive(ScraperCapacityLcy, nameof(ScraperCapacityLcy));
            Positive(SwellFactor, nameof(SwellFactor));
            Positive(CutFillRatio, nameof(CutFillRatio));
            Positive(MaxDepthMm, nameof(MaxDepthMm));
            Positive(BladeWidthMm, nameof(BladeWidthMm));
            Positive(EquipmentLengthFt, nameof(EquipmentLengthFt));
            Positive(EquipmentWidthFt, nameof(EquipmentWidthFt));
            Positive(MinimumTurningDiameterFt, nameof(MinimumTurningDiameterFt));
            Positive(CutSpeedMph, nameof(CutSpeedMph));
            Positive(LoadedTravelSpeedMph, nameof(LoadedTravelSpeedMph));
            Positive(FillSpeedMph, nameof(FillSpeedMph));
            Positive(GradeSpeedMph, nameof(GradeSpeedMph));
            Positive(UnloadedTravelSpeedMph, nameof(UnloadedTravelSpeedMph));
            Positive(TurnSpeedMph, nameof(TurnSpeedMph));
            Positive(FieldEfficiency, nameof(FieldEfficiency));
            Positive(MaxFuelGalPerHour, nameof(MaxFuelGalPerHour));
            Positive(DieselPricePerGallon, nameof(DieselPricePerGallon));
            NotNegative(StopBcyPerAcre, nameof(StopBcyPerAcre));
            NotNegative(LeaveFieldFt, nameof(LeaveFieldFt));
            NotNegative(MaxStepMm, nameof(MaxStepMm));
            NotNegative(SmallestLoadPct, nameof(SmallestLoadPct));
            if (Pivot != null)
            {
                NotNegative(Pivot.ArmLengthFt, nameof(Pivot.ArmLengthFt));
                NotNegative(Pivot.ArmWidthFt, nameof(Pivot.ArmWidthFt));
                NotNegative(Pivot.ClearanceFt, nameof(Pivot.ClearanceFt));
                NotNegative(Pivot.PointClearanceFt, nameof(Pivot.PointClearanceFt));
            }
        }

        private static void Positive(Double Value, String Name)
        {
            if (!(Value > 0.0) || Double.IsInfinity(Value))
            {
                throw new ArgumentOutOfRangeException(Name, Value, "Must be above zero.");
            }
        }

        private static void NotNegative(Double Value, String Name)
        {
            if (!(Value >= 0.0) || Double.IsInfinity(Value))
            {
                throw new ArgumentOutOfRangeException(Name, Value, "Must be zero or more.");
            }
        }
    }
}

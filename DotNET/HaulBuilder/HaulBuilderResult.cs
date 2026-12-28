using System.Globalization;
using System.Text;

namespace HaulBuilder
{
    /// <summary>One surveyed point after the last haul.</summary>
    /// <param name="X">Easting in project metres.</param>
    /// <param name="Y">Northing in project metres.</param>
    /// <param name="StartM">Ground minus design before the job, in metres. Positive is cut.</param>
    /// <param name="EndM">Ground minus design after the job, in metres.</param>
    /// <param name="Surface">Zero for open field, a road or pad number, or -1 for ground the machine never works: placed by hand at a well, or in a keep-out area. A keep-out area has no cut or fill.</param>
    /// <param name="LeftLowM">How far below the design the plan means to leave the point, in metres, because the field is short of dirt.</param>
    public readonly record struct SurfacePoint(Double X, Double Y, Double StartM, Double EndM, Int32 Surface, Double LeftLowM = 0.0);

    /// <summary>The finished plan.</summary>
    public sealed class HaulBuilderResult
    {
        /// <summary>Gets the options the plan was made with.</summary>
        public required HaulBuilderOptions Options { get; init; }

        /// <summary>Gets the surveyed field.</summary>
        public required AgdField Field { get; init; }

        /// <summary>Gets the route, in driving order.</summary>
        public required IReadOnlyList<RoutePoint> Route { get; init; }

        /// <summary>Gets every blade-down run, in driving order.</summary>
        public required IReadOnlyList<RouteRun> Runs { get; init; }

        /// <summary>Gets the ground before and after.</summary>
        public required IReadOnlyList<SurfacePoint> Surface { get; init; }

        /// <summary>Gets the roads and pads.</summary>
        public required IReadOnlyList<RaisedSurface> RoadsAndPads { get; init; }

        /// <summary>Gets the result of driving the finished route over the original survey.</summary>
        public required RouteReport Check { get; init; }

        /// <summary>Gets the number of hauls.</summary>
        public Int32 HaulCount { get; internal init; }

        /// <summary>Gets the bank yards in each haul.</summary>
        public required IReadOnlyList<Double> Loads { get; init; }

        /// <summary>Gets the bank yards a full bowl holds.</summary>
        public Double BowlBcy { get; internal init; }

        /// <summary>Gets the field area.</summary>
        public Double Acres { get; internal init; }

        /// <summary>Gets the field area without the keep-out areas. The stop point counts these acres.</summary>
        public Double WorkAcres { get; internal init; }

        /// <summary>Gets the bank yards outside the tolerance before the job.</summary>
        public Double CutBcy { get; internal init; }

        /// <summary>Gets the bank yards outside the tolerance after the job.</summary>
        public Double CutLeftBcy { get; internal init; }

        /// <summary>
        /// Gets the part of <see cref="CutLeftBcy"/> in corners the machine cannot drive over within the field limit.
        /// It is not counted toward the stop point.
        /// </summary>
        public Double CutOutOfReachBcy { get; internal init; }

        /// <summary>Gets the bank yards needed to fill what is still low.</summary>
        public Double FillLeftBcy { get; internal init; }

        /// <summary>Gets the bank yards the design cuts beyond what its fills need, where the machine can work. Negative is a shortage.</summary>
        public Double SurplusBcy { get; internal init; }

        /// <summary>
        /// Gets how far below the design the fills are left, in metres, because the field is short of dirt.
        /// Fills shallower than this are not made at all. Zero when there is enough dirt.
        /// </summary>
        public Double LeftLowM { get; internal init; }

        /// <summary>Gets how far the field design was lowered to supply the roads and pads.</summary>
        public Double FieldLoweredM { get; internal init; }

        /// <summary>Gets where to park the pivot arm, in order. Empty without a pivot.</summary>
        public IReadOnlyList<PivotStop> PivotStops { get; internal init; } = Array.Empty<PivotStop>();

        /// <summary>Gets the length of the pivot arm in metres. Zero without a pivot.</summary>
        public Double PivotArmM { get; internal init; }

        /// <summary>Gets why hauling stopped.</summary>
        public String StopReason { get; internal init; } = String.Empty;

        /// <summary>Gets the share of the field within the tolerance.</summary>
        public Double FinishedShare { get; internal init; }

        /// <summary>Gets the driving hours.</summary>
        public Double DrivingHours
        {
            get { return Check.Hours; }
        }

        /// <summary>Gets the hours to allow, with breaks and delays.</summary>
        public Double ScheduledHours
        {
            get { return Check.Hours / Options.FieldEfficiency; }
        }

        /// <summary>Gets the diesel cost.</summary>
        public Double DieselCost
        {
            get { return Check.Gallons * Options.DieselPricePerGallon; }
        }

        /// <summary>Gets the yards per acre still to cut where the machine can reach.</summary>
        public Double LeftPerAcre
        {
            get { return (CutLeftBcy - CutOutOfReachBcy) / Math.Max(1e-6, WorkAcres); }
        }

        /// <summary>Writes the plan summary.</summary>
        /// <returns>The text.</returns>
        public String Summary()
        {
            StringBuilder Text = new StringBuilder();
            void Line(String Format, params Object[] Values)
            {
                Text.AppendLine(String.Format(CultureInfo.InvariantCulture, Format, Values));
            }

            Double Moved = Loads.Sum();
            Line("Field            {0:F1} acres, {1:F0} yd to cut", Acres, CutBcy);
            if (Acres - WorkAcres > 1e-6)
            {
                Line("Kept out of      {0:F2} acres", Acres - WorkAcres);
            }

            if (Math.Abs(SurplusBcy) > 0.02 * CutBcy)
            {
                Line("Balance          the design has {0:F0} yd {1}", Math.Abs(SurplusBcy), (SurplusBcy > 0.0) ? "more cut in reach than its fills need" : "less cut in reach than its fills need");
            }

            if (LeftLowM > 0.0)
            {
                Line("Left low         the fills stop {0:F0} mm below the design, so the dirt goes round evenly", 1000.0 * LeftLowM);
            }

            Line("Hauls            {0}, average {1:F1} yd of a {2:F1} yd bowl ({3:F0}%)", HaulCount, Moved / Math.Max(1, HaulCount), BowlBcy, 100.0 * Moved / Math.Max(1, HaulCount) / BowlBcy);
            Line("Moved            {0:F0} yd", Moved);
            Line("Diesel           ${0:F0}, {1:F0} gal, ${2:F3} per yd", DieselCost, Check.Gallons, DieselCost / Math.Max(1.0, Moved));
            Line("Driving          {0:F1} h, {1:F0} km ({2:F0} km turning)", Check.Hours, Check.DistanceM.Values.Sum() / 1000.0, Check.TurningM / 1000.0);
            Line("Left to cut      {0:F0} yd, {1:F1} yd per acre", CutLeftBcy - CutOutOfReachBcy, LeftPerAcre);
            Line("Out of reach     {0:F0} yd in corners the machine cannot drive over", CutOutOfReachBcy);
            Line("Left to fill     {0:F0} yd", FillLeftBcy);
            Line("Within {0:F0} mm     {1:F1}% of the field", Options.ToleranceMm, 100.0 * FinishedShare);
            if (RoadsAndPads.Count > 0)
            {
                Line("Field lowered    {0:F0} mm to supply roads and pads", 1000.0 * FieldLoweredM);
            }

            foreach (RaisedSurface Built in RoadsAndPads)
            {
                Line("{0,-16} {1:F0} yd, {2:F0} mm high, {3:F1} m wide: {4:F1}% within {5:F0} mm, {6:F1} yd short{7}", Built.Name, Built.FillBcy, 1000.0 * Built.BuildHeightM, Built.WidthM, 100.0 * Built.FinishedShare, Options.ToleranceMm, Built.FillLeftBcy, (Built.HandFillBcy > 0.05) ? String.Format(CultureInfo.InvariantCulture, ", {0:F1} yd by hand at the well", Built.HandFillBcy) : String.Empty);
            }

            foreach (PivotStop Stop in PivotStops)
            {
                Line("Pivot arm        hauls {0} to {1} at {2:F0} degrees{3}", Stop.FirstHaul, Stop.LastHaul, Stop.BearingDeg, (Stop.TurnDeg == 0.0) ? String.Empty : String.Format(CultureInfo.InvariantCulture, ", turned {0:F0} degrees {1}", Math.Abs(Stop.TurnDeg), (Stop.TurnDeg > 0.0) ? "clockwise" : "counterclockwise"));
            }

            Line("Stopped          {0}", StopReason);
            Line("Deepest trench   {0:F0} mm below both sides, after haul {1}", 1000.0 * Check.DeepestTrenchM, Check.DeepestTrenchHaul);
            Line("Route check      {0}: {1} breaks, {2} tight turns, {3} points without room, {4} unbalanced hauls, worst run off by {5:F2} yd{6}", Check.Good ? "good" : "FAULTS", Check.Breaks, Check.TightTurns, Check.NoRoom, Check.Unbalanced, Check.WorstRunErrorBcy, (PivotStops.Count == 0) ? String.Empty : String.Format(CultureInfo.InvariantCulture, ", {0} points too near the pivot", Check.NearPivot));
            return Text.ToString();
        }
    }
}

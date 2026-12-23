using System.Text.Json;
using System.Text.Json.Serialization;

using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// One field's settings, taken from a Designer haul-builder trace.
    /// Values the current library does not have are listed and not applied.
    /// </summary>
    internal sealed class FieldSettings
    {
        /// <summary>Gets or sets the field key, such as <c>shop2</c>.</summary>
        public String Field { get; set; } = String.Empty;

        /// <summary>Gets or sets where the values came from, including the trace file.</summary>
        public String Source { get; set; } = String.Empty;

        /// <summary>
        /// Gets or sets whether equipment may leave the field.
        /// Null leaves the library default.
        /// </summary>
        public Boolean? AllowLeaveField { get; set; }

        /// <summary>
        /// Gets or sets whether the guidance CSV text is built.
        /// Null leaves the library default. Designer sets this false.
        /// </summary>
        public Boolean? IncludeGuidanceCsv { get; set; }

        /// <summary>
        /// Gets or sets the maximum depth in millimetres, as Designer passed it.
        /// The engine rounds this on entry.
        /// </summary>
        public Double? MaxDepthMm { get; set; }

        /// <summary>
        /// Gets or sets the finish tolerance in millimetres, as Designer passed it.
        /// The engine rounds this on entry.
        /// </summary>
        public Double? ToleranceMm { get; set; }

        /// <summary>
        /// Gets or sets the grade band in millimetres.
        /// Null leaves it off. The reference settings files omit it.
        /// </summary>
        public Double? GradeToleranceMm { get; set; }

        /// <summary>
        /// Gets or sets the publish floor as a fraction of the bowl.
        /// Null leaves it off. The reference settings files omit it.
        /// </summary>
        public Double? MinTripLoadPct { get; set; }

        /// <summary>
        /// Gets or sets whether the residue sweep runs.
        /// Null leaves it off.
        /// </summary>
        public Boolean? ResidueSweep { get; set; }

        /// <summary>
        /// Gets or sets the blade-up cap in metres.
        /// Null leaves it off. The reference settings files omit it.
        /// </summary>
        public Double? MaxBladeUpTransitM { get; set; }

        /// <summary>
        /// Gets or sets the old lineup name, <c>Current</c> or <c>Join1m</c>.
        /// Null or empty leaves the lengths to the profile.
        /// <c>Join1m</c> stores a 1 m entry and a zero exit. An explicit length then replaces that.
        /// </summary>
        [JsonPropertyName("lineupMode")]
        public String? LineupModeName { get; set; }

        /// <summary>
        /// Gets or sets the entry straight in feet.
        /// Null leaves the mode, the profile, or the equipment length.
        /// </summary>
        public Double? EntryLineupFt { get; set; }

        /// <summary>
        /// Gets or sets the exit straight in feet.
        /// Null leaves the mode, the profile, or the equipment length.
        /// </summary>
        public Double? ExitStraightFt { get; set; }

        /// <summary>
        /// Gets or sets the plan profile name, <c>Finish</c> or <c>Intermediate</c>.
        /// Null or empty leaves <see cref="PlanProfile.Finish"/>.
        /// </summary>
        [JsonPropertyName("planProfile")]
        public String? PlanProfileName { get; set; }

        /// <summary>Gets or sets the tractor and price inputs. Null leaves diesel unset.</summary>
        public DieselSettings? Diesel { get; set; }

        /// <summary>Gets or sets the roads Designer placed on this field.</summary>
        public List<RoadSetting> Roads { get; set; } = new List<RoadSetting>();

        /// <summary>Gets or sets the wells Designer placed on this field.</summary>
        public List<PadSetting> Pads { get; set; } = new List<PadSetting>();

        /// <summary>Gets or sets trace options that HEAD cannot apply.</summary>
        public List<IgnoredOption> IgnoredAtHead { get; set; } = new List<IgnoredOption>();

        /// <summary>Reads a settings file.</summary>
        /// <param name="Path">JSON path.</param>
        /// <returns>The settings.</returns>
        public static FieldSettings Load
            (
            String Path
            )
        {
            FieldSettings? Settings = JsonSerializer.Deserialize<FieldSettings>(
                File.ReadAllText(Path),
                Json());
            if (Settings == null)
            {
                throw new InvalidOperationException("Empty settings: " + Path);
            }

            return Settings;
        }

        /// <summary>
        /// Copies the values HEAD understands onto a fresh option set.
        /// </summary>
        /// <param name="Options">Options still at the library defaults.</param>
        public void Apply
            (
            HaulBuilderOptions Options
            )
        {
            if (AllowLeaveField.HasValue)
            {
                Options.AllowLeaveField = AllowLeaveField.Value;
            }

            if (IncludeGuidanceCsv.HasValue)
            {
                Options.IncludeGuidanceCsv = IncludeGuidanceCsv.Value;
            }

            if (MaxDepthMm.HasValue)
            {
                Options.MaxDepthMm = MaxDepthMm.Value;
            }

            if (ToleranceMm.HasValue)
            {
                Options.ToleranceMm = ToleranceMm.Value;
            }

            if (GradeToleranceMm.HasValue)
            {
                Options.GradeToleranceMm = GradeToleranceMm.Value;
            }

            if (MinTripLoadPct.HasValue)
            {
                Options.MinTripLoadPct = MinTripLoadPct.Value;
            }

            if (ResidueSweep.HasValue)
            {
                Options.ResidueSweep = ResidueSweep.Value;
            }

            if (MaxBladeUpTransitM.HasValue)
            {
                Options.MaxBladeUpTransitM = MaxBladeUpTransitM.Value;
            }

            if (String.Equals(LineupModeName, "Join1m", StringComparison.OrdinalIgnoreCase))
            {
                // Old settings files named the short join. The two lengths are the setting now.
                Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
                Options.ExitStraightFt = 0.0;
            }
            else if (!String.IsNullOrWhiteSpace(LineupModeName)
                && !String.Equals(LineupModeName, "Current", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Lineup mode must be Current or Join1m. Got " + LineupModeName);
            }

            if (EntryLineupFt.HasValue)
            {
                Options.EntryLineupFt = EntryLineupFt.Value;
            }

            if (ExitStraightFt.HasValue)
            {
                Options.ExitStraightFt = ExitStraightFt.Value;
            }

            if (!String.IsNullOrWhiteSpace(PlanProfileName))
            {
                if (!Enum.TryParse(PlanProfileName, ignoreCase: true, out PlanProfile Profile))
                {
                    throw new InvalidOperationException(
                        "Plan profile must be Finish or Intermediate. Got " + PlanProfileName);
                }

                Options.PlanProfile = Profile;
            }

            if (Diesel != null)
            {
                Options.Diesel.MaxFuelGalPerHour = Diesel.MaxFuelGalPerHour;
                Options.Diesel.MaxDrawbarHp = Diesel.MaxDrawbarHp;
                Options.Diesel.PricePerGallon = Diesel.PricePerGallon;
            }

            foreach (RoadSetting Road in Roads)
            {
                Options.Roads.Add(Road.ToCentreline());
            }

            foreach (PadSetting Pad in Pads)
            {
                Options.WellPads.Add(Pad.ToPad(Options.PadClearanceFt));
            }
        }

        /// <summary>JSON options for the settings files.</summary>
        /// <returns>Camel-case options.</returns>
        private static JsonSerializerOptions Json
            (
            )
        {
            return new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                PropertyNameCaseInsensitive = true,
                DefaultIgnoreCondition = JsonIgnoreCondition.Never,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };
        }
    }

    /// <summary>One placed road, in the units a Designer project stores.</summary>
    internal sealed class RoadSetting
    {
        /// <summary>Gets or sets the vertices, each latitude then longitude in degrees.</summary>
        public List<Double[]> LatLon { get; set; } = new List<Double[]>();

        /// <summary>Gets or sets the roadbed width in metres.</summary>
        public Double BedWidthM { get; set; }

        /// <summary>Gets or sets the shoulder height in metres.</summary>
        public Double HeightM { get; set; }

        /// <summary>Gets or sets the side slope, run over rise.</summary>
        public Double SideSlope { get; set; }

        /// <summary>Builds the centreline the way Designer builds a placed road.</summary>
        /// <returns>The centreline in UTM metres.</returns>
        public RoadCentreline ToCentreline
            (
            )
        {
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>();
            foreach (Double[] Vertex in LatLon)
            {
                Points.Add(FeatureProjection.ToUtm(Vertex[0], Vertex[1]));
            }

            return new RoadCentreline(Points)
            {
                MinLanes = 1,
                MinRoadbedFt = BedWidthM / 0.3048,
                HeightFt = HeightM / 0.3048,
                SideSlope = SideSlope,
            };
        }
    }

    /// <summary>One well, in the units a Designer project stores.</summary>
    internal sealed class PadSetting
    {
        /// <summary>Gets or sets the latitude in degrees.</summary>
        public Double Lat { get; set; }

        /// <summary>Gets or sets the longitude in degrees.</summary>
        public Double Lon { get; set; }

        /// <summary>Gets or sets the pad top diameter in metres.</summary>
        public Double PadDiameterM { get; set; }

        /// <summary>Builds the pad the way Designer builds a placed well.</summary>
        /// <param name="ClearanceFt">Pad clearance from the options, in feet.</param>
        /// <returns>The pad in UTM metres.</returns>
        public WellPad ToPad
            (
            Double ClearanceFt
            )
        {
            (Double X, Double Y) At = FeatureProjection.ToUtm(Lat, Lon);
            WellPad Pad = new WellPad(At.X, At.Y);
            Double RadiusFt = PadDiameterM / 0.3048 * 0.5;
            if (RadiusFt > ClearanceFt)
            {
                Pad.DesignTurnRadiusFt = RadiusFt - ClearanceFt;
                return Pad;
            }

            Pad.ClearanceFt = 0.0;
            Pad.DesignTurnRadiusFt = RadiusFt;
            return Pad;
        }
    }

    /// <summary>Projects feature vertices to WGS 84 UTM metres.</summary>
    internal static class FeatureProjection
    {
        /// <summary>Converts one point.</summary>
        /// <param name="LatDeg">Latitude in degrees.</param>
        /// <param name="LonDeg">Longitude in degrees.</param>
        /// <returns>Easting and northing in metres.</returns>
        internal static (Double X, Double Y) ToUtm
            (
            Double LatDeg,
            Double LonDeg
            )
        {
            const Double A = 6378137.0;
            const Double F = 1.0 / 298.257223563;
            const Double K0 = 0.9996;
            Double E2 = F * (2.0 - F);
            Double Ep2 = E2 / (1.0 - E2);
            Int32 Zone = (Int32)Math.Floor((LonDeg + 180.0) / 6.0) + 1;
            Double Lat = LatDeg * Math.PI / 180.0;
            Double Dl = (LonDeg - ((Zone * 6.0) - 183.0)) * Math.PI / 180.0;
            Double N = A / Math.Sqrt(1.0 - (E2 * Math.Sin(Lat) * Math.Sin(Lat)));
            Double T = Math.Tan(Lat) * Math.Tan(Lat);
            Double C = Ep2 * Math.Cos(Lat) * Math.Cos(Lat);
            Double Q = Math.Cos(Lat) * Dl;
            Double M = A * (((1.0 - (E2 / 4.0) - (3.0 * E2 * E2 / 64.0) - (5.0 * E2 * E2 * E2 / 256.0)) * Lat)
                - (((3.0 * E2 / 8.0) + (3.0 * E2 * E2 / 32.0) + (45.0 * E2 * E2 * E2 / 1024.0)) * Math.Sin(2.0 * Lat))
                + (((15.0 * E2 * E2 / 256.0) + (45.0 * E2 * E2 * E2 / 1024.0)) * Math.Sin(4.0 * Lat))
                - ((35.0 * E2 * E2 * E2 / 3072.0) * Math.Sin(6.0 * Lat)));
            Double X = (K0 * N * (Q + ((1.0 - T + C) * Math.Pow(Q, 3.0) / 6.0)
                + ((5.0 - (18.0 * T) + (T * T) + (72.0 * C) - (58.0 * Ep2)) * Math.Pow(Q, 5.0) / 120.0))) + 500000.0;
            Double Y = K0 * (M + (N * Math.Tan(Lat) * ((Q * Q / 2.0)
                + ((5.0 - T + (9.0 * C) + (4.0 * C * C)) * Math.Pow(Q, 4.0) / 24.0)
                + ((61.0 - (58.0 * T) + (T * T) + (600.0 * C) - (330.0 * Ep2)) * Math.Pow(Q, 6.0) / 720.0))));
            return (X, LatDeg < 0.0 ? Y + 10000000.0 : Y);
        }
    }

    /// <summary>
    /// Tractor and price inputs copied from a Designer trace.
    /// The other diesel fields in the trace were unset.
    /// </summary>
    internal sealed class DieselSettings
    {
        /// <summary>Gets or sets full-load fuel use in gallons per hour.</summary>
        public Double? MaxFuelGalPerHour { get; set; }

        /// <summary>Gets or sets maximum drawbar horsepower.</summary>
        public Double? MaxDrawbarHp { get; set; }

        /// <summary>Gets or sets the diesel price in dollars per US gallon.</summary>
        public Double? PricePerGallon { get; set; }
    }

    /// <summary>
    /// A trace option the current library does not apply.
    /// </summary>
    internal sealed class IgnoredOption
    {
        /// <summary>Gets or sets the option name as the trace or the later library calls it.</summary>
        public String Option { get; set; } = String.Empty;

        /// <summary>Gets or sets the value printed in the Designer trace.</summary>
        public String TraceValue { get; set; } = String.Empty;

        /// <summary>Gets or sets why HEAD does not apply it.</summary>
        public String Reason { get; set; } = String.Empty;
    }
}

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

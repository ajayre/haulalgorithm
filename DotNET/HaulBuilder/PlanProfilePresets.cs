namespace HaulBuilder
{
    /// <summary>
    /// Which profile options the caller assigned.
    /// A property left at its default is not in the set, so the profile may fill it.
    /// </summary>
    [System.Flags]
    internal enum ProfileOptionMarks
    {
        /// <summary>No profile option was assigned.</summary>
        None = 0,

        /// <summary><see cref="HaulBuilderOptions.GradeToleranceMm"/> was assigned.</summary>
        GradeToleranceMm = 1,

        /// <summary><see cref="HaulBuilderOptions.MinTripLoadPct"/> was assigned.</summary>
        MinTripLoadPct = 2,

        /// <summary><see cref="HaulBuilderOptions.ResidueSweep"/> was assigned.</summary>
        ResidueSweep = 4,

        /// <summary><see cref="HaulBuilderOptions.MaxBladeUpTransitM"/> was assigned.</summary>
        MaxBladeUpTransitM = 8,

        /// <summary><see cref="HaulBuilderOptions.LineupMode"/> was assigned.</summary>
        LineupMode = 16,

        /// <summary><see cref="HaulBuilderOptions.EntryLineupFt"/> was assigned.</summary>
        EntryLineupFt = 32,

        /// <summary><see cref="HaulBuilderOptions.ExitStraightFt"/> was assigned.</summary>
        ExitStraightFt = 64,
    }

    /// <summary>
    /// Where each profile option's value came from, after <see cref="PlanProfilePresets.Apply"/>.
    /// The trace header prints this. Planning does not read it.
    /// </summary>
    internal sealed class ProfileSources
    {
        /// <summary>True when the grade band was filled by the profile.</summary>
        public Boolean GradeToleranceFromProfile;

        /// <summary>True when the publish floor was filled by the profile.</summary>
        public Boolean MinTripLoadFromProfile;

        /// <summary>True when the residue sweep was filled by the profile.</summary>
        public Boolean ResidueSweepFromProfile;

        /// <summary>True when the blade-up cap was filled by the profile.</summary>
        public Boolean MaxBladeUpFromProfile;

        /// <summary>True when leave-field permission was filled by the profile.</summary>
        public Boolean AllowLeaveFromProfile;

        /// <summary>
        /// The word the trace uses for one option.
        /// </summary>
        /// <param name="FromProfile">True when the profile wrote the value.</param>
        /// <returns><c>profile</c> or <c>explicit</c>.</returns>
        public static String Word
            (
            Boolean FromProfile
            )
        {
            return FromProfile ? "profile" : "explicit";
        }
    }

    /// <summary>
    /// Fills the profile options from <see cref="HaulBuilderOptions.PlanProfile"/>
    /// where the caller did not assign them. An assigned option wins, including an assigned zero.
    /// Intermediate writes the lineup lengths. It does not write <see cref="LineupMode"/>.
    /// </summary>
    internal static class PlanProfilePresets
    {
        /// <summary>Intermediate grade band, in millimetres.</summary>
        public const Double INTERMEDIATE_GRADE_MM = 25.0;

        /// <summary>Intermediate publish floor, as a fraction of the bowl. 25 percent.</summary>
        public const Double INTERMEDIATE_FLOOR = 0.25;

        /// <summary>Intermediate blade-up cap, in metres. Zero leaves the cap off.</summary>
        public const Double INTERMEDIATE_BLADE_UP_M = 0.0;

        /// <summary>
        /// Writes the profile into the options the run will read.
        /// The caller's object is not this copy. Assigned options are left alone.
        /// </summary>
        /// <param name="Options">Cloned options. Not null.</param>
        internal static void Apply
            (
            HaulBuilderOptions Options
            )
        {
            if (Options == null)
            {
                throw new ArgumentNullException(nameof(Options));
            }

            Boolean Intermediate = Options.PlanProfile == PlanProfile.Intermediate;
            ProfileSources Sources = new ProfileSources();

            // An explicit zero is a choice. Only a property the caller never assigned is filled.
            if (!Options.ProfileOptionWasSet(ProfileOptionMarks.GradeToleranceMm))
            {
                Options.GradeToleranceMm = Intermediate ? INTERMEDIATE_GRADE_MM : 0.0;
                Sources.GradeToleranceFromProfile = true;
            }

            if (!Options.ProfileOptionWasSet(ProfileOptionMarks.MinTripLoadPct))
            {
                Options.MinTripLoadPct = Intermediate ? INTERMEDIATE_FLOOR : 0.0;
                Sources.MinTripLoadFromProfile = true;
            }

            if (!Options.ProfileOptionWasSet(ProfileOptionMarks.ResidueSweep))
            {
                Options.ResidueSweep = Intermediate;
                Sources.ResidueSweepFromProfile = true;
            }

            if (!Options.ProfileOptionWasSet(ProfileOptionMarks.MaxBladeUpTransitM))
            {
                Options.MaxBladeUpTransitM = Intermediate ? INTERMEDIATE_BLADE_UP_M : 0.0;
                Sources.MaxBladeUpFromProfile = true;
            }

            // The lengths replace the mode. Intermediate is 1 m in and no exit straight.
            // An explicit length or an explicit mode already won, so the profile leaves those alone.
            if (Intermediate
                && !Options.ProfileOptionWasSet(ProfileOptionMarks.LineupMode)
                && !Options.ProfileOptionWasSet(ProfileOptionMarks.EntryLineupFt))
            {
                Options.SetEntryLineupFromProfile(LineupLengths.JOIN_ENTRY_FT);
            }

            if (Intermediate
                && !Options.ProfileOptionWasSet(ProfileOptionMarks.LineupMode)
                && !Options.ProfileOptionWasSet(ProfileOptionMarks.ExitStraightFt))
            {
                Options.SetExitStraightFromProfile(LineupLengths.MIN_EXIT_FT);
            }

            if (!Options.Guidance.AllowLeaveFieldWasSet)
            {
                // Finish keeps the caller's value, which is false when nobody set it.
                // Intermediate turns leaving on unless the caller already chose.
                if (Intermediate)
                {
                    Options.Guidance.AllowLeaveField = true;
                }

                Sources.AllowLeaveFromProfile = true;
            }

            Options.ProfileSources = Sources;
        }
    }
}

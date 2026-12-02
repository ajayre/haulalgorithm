namespace HaulBuilder.Tests
{
    /// <summary>
    /// A profile fills only the options the caller left unset.
    /// Finish stays on today's defaults. An explicit value wins, including zero.
    /// </summary>
    public sealed class PlanProfileTests
    {
        /// <summary>
        /// A new options object is Finish, and applying it does not turn the intermediate options on.
        /// </summary>
        [Fact]
        public void Finish_LeavesTodaysDefaults
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Assert.Equal(PlanProfile.Finish, Options.PlanProfile);
            PlanProfilePresets.Apply(Options);
            Assert.Equal(0.0, Options.GradeToleranceMm);
            Assert.Equal(0.0, Options.MinTripLoadPct);
            Assert.False(Options.ResidueSweep);
            Assert.Equal(0.0, Options.MaxBladeUpTransitM);
            Assert.Equal(LineupMode.Current, Options.LineupMode);
            Assert.Null(Options.EntryLineupFt);
            Assert.Null(Options.ExitStraightFt);
            Assert.Equal("equipment length", LineupLengths.EntrySource(Options));
            Assert.Equal("equipment length", LineupLengths.ExitSource(Options));
            Assert.False(Options.Guidance.AllowLeaveField);
            Assert.NotNull(Options.ProfileSources);
            Assert.True(Options.ProfileSources.GradeToleranceFromProfile);
            Assert.True(Options.ProfileSources.AllowLeaveFromProfile);
        }

        /// <summary>
        /// Intermediate fills every unset option, and an explicit zero grade band stays zero.
        /// Leave-field permission turns on only when the caller did not set it.
        /// </summary>
        [Fact]
        public void Intermediate_FillsUnset_AndExplicitZeroWins
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.PlanProfile = PlanProfile.Intermediate;
            Options.GradeToleranceMm = 0.0;
            PlanProfilePresets.Apply(Options);
            Assert.Equal(0.0, Options.GradeToleranceMm);
            Assert.Equal(0.25, Options.MinTripLoadPct);
            Assert.True(Options.ResidueSweep);
            Assert.Equal(0.0, Options.MaxBladeUpTransitM);
            Assert.Equal(LineupMode.Current, Options.LineupMode);
            Assert.Equal(LineupLengths.JOIN_ENTRY_FT, Options.EntryLineupFt!.Value);
            Assert.Equal(0.0, Options.ExitStraightFt);
            Assert.Equal("profile", LineupLengths.EntrySource(Options));
            Assert.Equal("profile", LineupLengths.ExitSource(Options));
            Assert.True(Options.Guidance.AllowLeaveField);
            Assert.False(Options.ProfileSources!.GradeToleranceFromProfile);
            Assert.True(Options.ProfileSources.MinTripLoadFromProfile);
            Assert.True(Options.ProfileSources.AllowLeaveFromProfile);
        }

        /// <summary>
        /// An explicit leave-field choice survives Intermediate, and a clone still lets the profile fill the rest.
        /// </summary>
        [Fact]
        public void Clone_KeepsExplicitMarks_AndDoesNotApplyToTheCaller
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.PlanProfile = PlanProfile.Intermediate;
            Options.GradeToleranceMm = 10.0;
            Options.Guidance.AllowLeaveField = false;
            HaulBuilderOptions Copy = Options.Clone();
            PlanProfilePresets.Apply(Copy);
            Assert.Equal(10.0, Options.GradeToleranceMm);
            Assert.False(Options.Guidance.AllowLeaveField);
            Assert.Equal(10.0, Copy.GradeToleranceMm);
            Assert.False(Copy.Guidance.AllowLeaveField);
            Assert.Equal(0.0, Copy.MaxBladeUpTransitM);
            Assert.Equal(LineupLengths.JOIN_ENTRY_FT, Copy.EntryLineupFt!.Value);
            Assert.Equal(0.0, Copy.ExitStraightFt);
            Assert.Equal("profile", LineupLengths.EntrySource(Copy));
            Assert.False(Copy.ProfileSources!.AllowLeaveFromProfile);
            Assert.True(Copy.ProfileSources.MaxBladeUpFromProfile);
        }
    }
}

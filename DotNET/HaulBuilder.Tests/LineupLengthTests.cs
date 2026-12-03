namespace HaulBuilder.Tests
{
    /// <summary>
    /// The entry and the exit are two lengths. Unset means the equipment length.
    /// The lineup mode is only the old names for those two lengths, and an explicit length wins.
    /// </summary>
    public sealed class LineupLengthTests
    {
        /// <summary>
        /// A new options object leaves both lengths unset, so each one is the equipment length.
        /// </summary>
        [Fact]
        public void Defaults_UseTheEquipmentLength
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Assert.Null(Options.EntryLineupFt);
            Assert.Null(Options.ExitStraightFt);
            Assert.Equal(Options.EquipmentLengthFt, LineupLengths.EntryFeet(Options));
            Assert.Equal(Options.EquipmentLengthFt, LineupLengths.ExitFeet(Options));
            Assert.Equal("equipment length", LineupLengths.EntrySource(Options));
            Assert.Equal("equipment length", LineupLengths.ExitSource(Options));
            LineupLengths.Validate(Options);
        }

        /// <summary>
        /// The entry cannot be shorter than one metre. The exit can be zero and cannot be negative.
        /// </summary>
        [Fact]
        public void Minimums_RejectAShortEntry_AndANegativeExit
            (
            )
        {
            HaulBuilderOptions Short = new HaulBuilderOptions();
            Short.EntryLineupFt = 3.27;
            Assert.Throws<ArgumentOutOfRangeException>(() => LineupLengths.Validate(Short));

            HaulBuilderOptions Floor = new HaulBuilderOptions();
            Floor.EntryLineupFt = LineupLengths.MIN_ENTRY_FT;
            Floor.ExitStraightFt = 0.0;
            LineupLengths.Validate(Floor);

            HaulBuilderOptions Negative = new HaulBuilderOptions();
            Negative.ExitStraightFt = -0.1;
            Assert.Throws<ArgumentOutOfRangeException>(() => LineupLengths.Validate(Negative));
        }

        /// <summary>
        /// Join1m is 1 m in and no exit. Current is the equipment length at both ends.
        /// </summary>
        [Fact]
        public void Mode_MapsToTheTwoLengths
            (
            )
        {
            HaulBuilderOptions Join = new HaulBuilderOptions();
            Join.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Join.ExitStraightFt = 0.0;
            Assert.Equal(1.0, LineupLengths.EntryMetres(Join), 9);
            Assert.Equal(0.0, LineupLengths.ExitMetres(Join));
            Assert.Equal("explicit", LineupLengths.EntrySource(Join));
            Assert.Equal("explicit", LineupLengths.ExitSource(Join));

            HaulBuilderOptions Current = new HaulBuilderOptions();
            Current.EntryLineupFt = null;
            Current.ExitStraightFt = null;
            Assert.Equal(Current.EquipmentLengthFt, LineupLengths.EntryFeet(Current));
            Assert.Equal(Current.EquipmentLengthFt, LineupLengths.ExitFeet(Current));
            Assert.Equal("equipment length", LineupLengths.EntrySource(Current));
        }

        /// <summary>
        /// A typed length replaces the mode, and each end is independent.
        /// </summary>
        [Fact]
        public void ExplicitLength_WinsOverTheMode
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Options.ExitStraightFt = 0.0;
            Options.EntryLineupFt = 10.0;
            Assert.Equal(10.0, LineupLengths.EntryFeet(Options));
            Assert.Equal(0.0, LineupLengths.ExitFeet(Options));
            Assert.Equal("explicit", LineupLengths.EntrySource(Options));
            Assert.Equal("explicit", LineupLengths.ExitSource(Options));

            Options.ExitStraightFt = 4.0;
            Assert.Equal(4.0, LineupLengths.ExitFeet(Options));
        }

        /// <summary>
        /// Intermediate writes 1 m and 0. An explicit mode or an explicit length is left alone.
        /// Finish writes neither length.
        /// </summary>
        [Fact]
        public void Profile_SetsTheLengths_AndExplicitWins
            (
            )
        {
            HaulBuilderOptions Intermediate = new HaulBuilderOptions();
            Intermediate.PlanProfile = PlanProfile.Intermediate;
            PlanProfilePresets.Apply(Intermediate);
            Assert.Equal("profile", LineupLengths.EntrySource(Intermediate));
            Assert.Equal(1.0, LineupLengths.EntryMetres(Intermediate), 9);
            Assert.Equal(0.0, LineupLengths.ExitMetres(Intermediate));

            HaulBuilderOptions Kept = new HaulBuilderOptions();
            Kept.PlanProfile = PlanProfile.Intermediate;
            Kept.EntryLineupFt = null;
            Kept.ExitStraightFt = null;
            PlanProfilePresets.Apply(Kept);
            // Assigning null is explicit, so Intermediate leaves the equipment length in place.
            Assert.Null(Kept.EntryLineupFt);
            Assert.Equal(Kept.EquipmentLengthFt, LineupLengths.EntryFeet(Kept));
            Assert.Equal("equipment length", LineupLengths.EntrySource(Kept));

            HaulBuilderOptions Typed = new HaulBuilderOptions();
            Typed.PlanProfile = PlanProfile.Intermediate;
            Typed.EntryLineupFt = 12.0;
            Typed.ExitStraightFt = 6.0;
            PlanProfilePresets.Apply(Typed);
            Assert.Equal(12.0, LineupLengths.EntryFeet(Typed));
            Assert.Equal(6.0, LineupLengths.ExitFeet(Typed));
            Assert.Equal("explicit", LineupLengths.EntrySource(Typed));
            Assert.Equal("explicit", LineupLengths.ExitSource(Typed));
        }

        /// <summary>
        /// Minimum work length still means half the equipment length. The lineup lengths do not change it.
        /// </summary>
        [Fact]
        public void MinimumWorkLength_StaysHalfTheEquipmentLength
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EquipmentLengthFt = 40.0;
            Options.EntryLineupFt = 10.0;
            Options.ExitStraightFt = 0.0;
            Assert.Equal(20.0, Options.ResolveMinimumWorkLengthFt());
        }
    }
}

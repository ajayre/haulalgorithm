using System;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Scrap-trip speeds, the strip loop, the fillet, and the assist cap follow the scope,
    /// and stay on the built-in machine when no scope is set.
    /// </summary>
    public sealed class MachineSettingScopeTests
    {
        /// <summary>
        /// With no scope, every site keeps the built-in machine.
        /// </summary>
        [Fact]
        public void NoScope_UsesTheBuiltInMachine
            (
            )
        {
            Assert.False(SmallLoadRules.IsActive);
            Assert.Equal(4.0 * Constants.MPH_TO_MPS, ResidualPairing.V_LOAD_MS, 9);
            Assert.Equal(10.0 * Constants.MPH_TO_MPS, ResidualPairing.V_LOADED_MS, 9);
            Assert.Equal(13.0 * Constants.MPH_TO_MPS, ResidualPairing.V_EMPTY_MS, 9);
            Assert.Equal(5.0 * Constants.MPH_TO_MPS, ResidualPairing.V_SPREAD_MS, 9);
            Assert.Equal(FallbackTurnSeconds(), ResidualPairing.T_TURN_S, 9);
            Assert.Equal(4.0 * Constants.MPH_TO_MPS, StripLanes.V_CUT_MPS, 9);
            Assert.Equal(5.0 * Constants.MPH_TO_MPS, StripLanes.V_FILL_MPS, 9);
            Assert.Equal(35.0, StripLanes.T_LOOP_S, 9);
            Assert.Equal(24.0 + (100.0 / (10.0 * Constants.MPH_TO_MPS)) + (100.0 / (13.0 * Constants.MPH_TO_MPS)), ClusterHauling.HaulSeconds(100.0), 9);
            TimeParams Clock = FlowRibbonSearch.DefaultClock();
            Assert.Equal(4.0, Clock.CutSpeedMph, 9);
            Assert.Equal(10.0, Clock.LoadedTravelSpeedMph, 9);
            Assert.Equal(5.0, Clock.FillSpeedMph, 9);
            Assert.Equal(13.0, Clock.UnloadedTravelSpeedMph, 9);
            Assert.Equal(4.0, Clock.TurnSpeedMph, 9);
            Assert.Equal(FallbackRadiusM(), CoveragePlanner.RibbonFilletRadiusM(), 9);
            Assert.Equal(45.0 * Constants.FEET_TO_METERS, TransitPlanner.ManualAssistCapM(45.0 * Constants.FEET_TO_METERS), 9);
            TimeParams Gap = new TimeParams(4, 10, 5, 13, 12, 12);
            Assert.Equal(100.0 / (5.0 * Constants.MPH_TO_MPS), TripGuidance.GradeGapSeconds(100.0, Gap), 9);
        }

        /// <summary>
        /// A live scope replaces the built-in speeds, the turn, the fillet, and the assist cap.
        /// </summary>
        [Fact]
        public void Scope_UsesTheUsersMachine
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions
            {
                CutSpeedMph = 3.0,
                LoadedTravelSpeedMph = 7.5,
                FillSpeedMph = 3.75,
                UnloadedTravelSpeedMph = 9.75,
                TurnSpeedMph = 3.0,
                MinimumTurningDiameterFt = 60.0,
            };
            using (SmallLoadRules.Push(Options))
            {
                Assert.Equal(3.0 * Constants.MPH_TO_MPS, ResidualPairing.V_LOAD_MS, 9);
                Assert.Equal(7.5 * Constants.MPH_TO_MPS, ResidualPairing.V_LOADED_MS, 9);
                Assert.Equal(9.75 * Constants.MPH_TO_MPS, ResidualPairing.V_EMPTY_MS, 9);
                Assert.Equal(3.75 * Constants.MPH_TO_MPS, ResidualPairing.V_SPREAD_MS, 9);
                Assert.Equal(TurnSeconds(60.0, 3.0), ResidualPairing.T_TURN_S, 9);
                Assert.Equal(3.0 * Constants.MPH_TO_MPS, StripLanes.V_CUT_MPS, 9);
                Assert.Equal(3.75 * Constants.MPH_TO_MPS, StripLanes.V_FILL_MPS, 9);
                Assert.Equal(35.0 * (60.0 / 45.0) * (4.0 / 3.0), StripLanes.T_LOOP_S, 9);
                Assert.Equal(24.0 + (80.0 / (7.5 * Constants.MPH_TO_MPS)) + (80.0 / (9.75 * Constants.MPH_TO_MPS)), ClusterHauling.HaulSeconds(80.0), 9);
                TimeParams Clock = FlowRibbonSearch.DefaultClock();
                Assert.Equal(3.0, Clock.CutSpeedMph, 9);
                Assert.Equal(7.5, Clock.LoadedTravelSpeedMph, 9);
                Assert.Equal(3.75, Clock.FillSpeedMph, 9);
                Assert.Equal(9.75, Clock.UnloadedTravelSpeedMph, 9);
                Assert.Equal(3.0, Clock.TurnSpeedMph, 9);
                Assert.Equal(60.0 * Constants.HALF_SCALE * Constants.FEET_TO_METERS, CoveragePlanner.RibbonFilletRadiusM(), 9);
                Assert.Equal(60.0 * Constants.FEET_TO_METERS, TransitPlanner.ManualAssistCapM(45.0 * Constants.FEET_TO_METERS), 9);
            }

            // The scope is gone. The built-in machine is back.
            Assert.Equal(35.0, StripLanes.T_LOOP_S, 9);
            Assert.Equal(45.0 * Constants.FEET_TO_METERS, TransitPlanner.ManualAssistCapM(45.0 * Constants.FEET_TO_METERS), 9);
        }

        /// <summary>
        /// A caller that names its own assist length keeps that length even while a scope is active.
        /// </summary>
        [Fact]
        public void Scope_KeepsAnExplicitAssistLength
            (
            )
        {
            using (SmallLoadRules.Push(new HaulBuilderOptions { MinimumTurningDiameterFt = 60.0 }))
            {
                Assert.Equal(10.0, TransitPlanner.ManualAssistCapM(10.0), 9);
            }
        }

        /// <summary>Half-turn seconds at 45 ft and 4 mph.</summary>
        /// <returns>Seconds.</returns>
        private static Double FallbackTurnSeconds
            (
            )
        {
            return TurnSeconds(Constants.DEFAULT_TURNING_CIRCLE_FT, Constants.DEFAULT_TURN_SPEED_MPH);
        }

        /// <summary>Half-turn seconds at a diameter and a turn speed.</summary>
        /// <param name="DiameterFt">Turning diameter in feet.</param>
        /// <param name="TurnMph">Turn speed in miles per hour.</param>
        /// <returns>Seconds.</returns>
        private static Double TurnSeconds
            (
            Double DiameterFt,
            Double TurnMph
            )
        {
            Double RadiusM = DiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            return (Math.PI * RadiusM) / (TurnMph * Constants.MPH_TO_MPS);
        }

        /// <summary>The 45 ft fillet radius.</summary>
        /// <returns>Metres.</returns>
        private static Double FallbackRadiusM
            (
            )
        {
            return Constants.DEFAULT_TURNING_CIRCLE_FT * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
        }
    }
}

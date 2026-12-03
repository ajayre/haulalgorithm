using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The publish floor and the residue sweep are off by default.
    /// Off leaves a short haul in the list. On drops it, and the top-up fraction stays where it was.
    /// </summary>
    public sealed class PublishFloorTests
    {
        /// <summary>
        /// A floor of zero does not rebuild the list, so today's hauls stay published.
        /// </summary>
        [Fact]
        public void FloorOff_KeepsAShortHaul
            (
            )
        {
            List<Pass> Passes = new List<Pass> { MakePass(1.0) };
            MinimumLoadGate.DropResult Dropped = MinimumLoadGate.Drop(Passes, 15.0, 0.0);
            Assert.Equal(0, Dropped.Count);
            Assert.Single(Passes);
        }

        /// <summary>
        /// A haul under the floor is removed. A haul over it stays.
        /// The cells on the removed haul are not copied onto the one that stays.
        /// </summary>
        [Fact]
        public void FloorOn_DropsTheShortHaulOnly
            (
            )
        {
            Pass Short = MakePass(1.0);
            Pass Full = MakePass(10.0);
            List<Pass> Passes = new List<Pass> { Short, Full };
            MinimumLoadGate.DropResult Dropped = MinimumLoadGate.Drop(Passes, 15.0, 0.25);
            Assert.Equal(1, Dropped.Count);
            Assert.Equal(1.0, Dropped.LoadBcy);
            Assert.Single(Passes);
            Assert.Same(Full, Passes[0]);
        }

        /// <summary>
        /// The publish floor is a different knob from the top-up fraction.
        /// Setting one leaves the other at its own default.
        /// </summary>
        [Fact]
        public void Floor_DoesNotChangeTheTopUpFraction
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.MinTripLoadPct = 0.25;
            Assert.Equal(SmallLoadRules.DEFAULT_MIN_TRIP_LOAD_PCT, Options.Optimization.PackingMinLoadPct);
            Assert.False(Options.ResidueSweep);
        }

        /// <summary>
        /// A road cell past the road tolerance is kept even when the load is under the floor.
        /// </summary>
        [Fact]
        public void FloorOn_KeepsARoadMiss
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.GradeToleranceMm = 25.0;
            using (SmallLoadRules.Push(Options))
            {
                Boolean[,] Road = new Boolean[1, 1];
                Road[0, 0] = true;
                SmallLoadRules.UseRoadTolerance(Road, 0.010);
                Pass Short = MakePass(1.0);
                Short.CutCells.Add(((0, 0), 0.020));
                List<Pass> Passes = new List<Pass> { Short };
                MinimumLoadGate.DropResult Dropped = MinimumLoadGate.Drop(Passes, 15.0, 0.25);
                Assert.Equal(0, Dropped.Count);
                Assert.Single(Passes);
            }
        }

        /// <summary>
        /// Disposing a band-on scope restores the band off, and the next scope does not see the previous floor.
        /// </summary>
        [Fact]
        public void Push_DoesNotLeakIntoTheNextScope
            (
            )
        {
            HaulBuilderOptions Band = new HaulBuilderOptions();
            Band.GradeToleranceMm = 25.0;
            Band.MinTripLoadPct = 0.25;
            Band.ResidueSweep = true;
            using (SmallLoadRules.Push(Band))
            {
                Assert.True(GradeWork.BandIsOn);
                Assert.Equal(0.25, SmallLoadRules.PublishFloor);
                Assert.True(SmallLoadRules.ResidueSweep);
            }

            HaulBuilderOptions Off = new HaulBuilderOptions();
            using (SmallLoadRules.Push(Off))
            {
                Assert.False(GradeWork.BandIsOn);
                Assert.Equal(0.0, SmallLoadRules.PublishFloor);
                Assert.False(SmallLoadRules.ResidueSweep);
            }

            Assert.False(GradeWork.BandIsOn);
            Assert.Equal(0.0, SmallLoadRules.PublishFloor);
        }

        /// <summary>Builds a haul with the given load and no cells.</summary>
        /// <param name="LoadBcy">Load in bank cubic yards.</param>
        /// <returns>The haul.</returns>
        private static Pass MakePass
            (
            Double LoadBcy
            )
        {
            return new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                LoadBcy,
                1.0,
                (0.0, 0.0),
                (1.0, 0.0),
                (2.0, 0.0),
                (3.0, 0.0));
        }
    }
}

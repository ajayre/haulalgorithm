using System;
using System.Collections.Generic;
using Xunit;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The travel sort may not drive a load before the loads it was planned to follow.
    /// </summary>
    public sealed class DigOrderTests
    {
        private const Double LIFT_M = 0.061;

        /// <summary>A load that takes the last of a cell waits for the full lifts above it.</summary>
        [Fact]
        public void FinishingLoadFollowsTheLiftsAboveIt()
        {
            List<Pass> Planned = new List<Pass>
            {
                MakePass(4, LIFT_M, HaulStage.Flow),
                MakePass(4, LIFT_M, HaulStage.Flow),
                MakePass(4, 0.020, HaulStage.Flow),
                MakePass(9, LIFT_M, HaulStage.Flow),
            };

            Assert.Equal(new[] { 0, 1, 2, 3 }, Drive(Planned, 2, 3, 1, 0));
        }

        /// <summary>Full lifts from the same cell are the same dirt, so the travel order stands.</summary>
        [Fact]
        public void FullLiftsKeepTheTravelOrder()
        {
            List<Pass> Planned = new List<Pass>
            {
                MakePass(4, LIFT_M, HaulStage.Flow),
                MakePass(4, LIFT_M, HaulStage.Flow),
                MakePass(9, LIFT_M, HaulStage.Flow),
            };

            Assert.Equal(new[] { 1, 2, 0 }, Drive(Planned, 1, 2, 0));
        }

        /// <summary>Correcting picks up what the main loads missed, so it is driven after all of them.</summary>
        [Fact]
        public void CorrectingFollowsEveryMainLoad()
        {
            List<Pass> Planned = new List<Pass>
            {
                MakePass(4, LIFT_M, HaulStage.Flow),
                MakePass(9, LIFT_M, HaulStage.Flow),
                MakePass(14, 0.020, HaulStage.Correcting),
            };

            Assert.Equal(new[] { 1, 0, 2 }, Drive(Planned, 2, 1, 0));
        }

        /// <summary>Applies the rule to one travel order.</summary>
        /// <param name="Planned">Loads in planned order.</param>
        /// <param name="Travel">Order the travel sort chose.</param>
        /// <returns>The order that is driven.</returns>
        private static List<Int32> Drive(List<Pass> Planned, params Int32[] Travel)
        {
            List<Pass> Ordered = new List<Pass>();
            foreach (Int32 Index in Travel)
            {
                Ordered.Add(Planned[Index]);
            }

            Route Route = DigOrder.Apply(
                new Route(new List<Int32>(Travel), Ordered, 0.0),
                Planned,
                LIFT_M,
                Obstacles.EMPTY_OBSTACLES);
            for (Int32 Index = 0; Index < Route.Order.Count; Index += 1)
            {
                Assert.Same(Planned[Route.Order[Index]], Route.OrderedPasses[Index]);
            }

            return Route.Order;
        }

        /// <summary>One cut cell in the given column, dumped in its own column.</summary>
        /// <param name="Column">Column of the load.</param>
        /// <param name="DepthM">Cut depth.</param>
        /// <param name="Stage">Stage that built the load.</param>
        /// <returns>The load.</returns>
        private static Pass MakePass(Int32 Column, Double DepthM, HaulStage Stage)
        {
            return new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)> { ((Column, 2), DepthM) },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)> { ((Column + 1, 20), LIFT_M) },
                1.0,
                50.0,
                (Column, 2.0),
                (Column, 3.0),
                (Column + 1.0, 20.0),
                (Column + 1.0, 21.0))
            {
                Stage = Stage,
            };
        }
    }
}

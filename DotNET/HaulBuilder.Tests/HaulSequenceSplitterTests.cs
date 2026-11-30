using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// A published haul is one loading sequence, and the booked load is the soil that sequence cuts.
    /// </summary>
    public sealed class HaulSequenceSplitterTests
    {
        /// <summary>
        /// Two cut islands that do not touch become two hauls. The soil is the same soil.
        /// </summary>
        [Fact]
        public void Apply_SplitsDetachedCutIslandsAndKeepsTheSoil()
        {
            Grid Grid = MakeGrid();
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 2), 0.05),
                    ((12, 12), 0.08),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 8), 0.05),
                    ((12, 8), 0.08),
                };
            Pass Original = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                (0.05 + 0.08) * Per,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Route Route = new Route(new List<Int32> { 0 }, new List<Pass> { Original }, 0.0);

            HaulSequenceSplitter.Apply(Route, Grid);

            Assert.Equal(2, Route.OrderedPasses.Count);
            Double Moved = 0.0;
            foreach (Pass Pass in Route.OrderedPasses)
            {
                Assert.Equal(1, HaulSequenceSplitter.CutPieceCount(Pass.CutCells));
                Double CutBcy = 0.0;
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
                {
                    CutBcy += Entry.DepthM * Per;
                }

                Double SpreadBcy = 0.0;
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
                {
                    SpreadBcy += Entry.DepthM * Per * Grid.Compaction;
                }

                Assert.Equal(CutBcy, Pass.LoadBcy, 6);
                Assert.Equal(CutBcy, SpreadBcy, 6);
                Moved += Pass.LoadBcy;
            }

            Assert.Equal((0.05 + 0.08) * Per, Moved, 6);
        }

        /// <summary>
        /// A list that leaves the cut and comes back is two hauls, even when the cells meet elsewhere.
        /// </summary>
        [Fact]
        public void Apply_SplitsAJumpInDriveOrder()
        {
            Grid Grid = MakeGrid();
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 2), 0.04),
                    ((8, 8), 0.05),
                    ((3, 2), 0.04),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 6), 0.04),
                    ((8, 6), 0.05),
                    ((3, 6), 0.04),
                };
            Pass Original = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                (0.04 + 0.05 + 0.04) * Per,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Route Route = new Route(new List<Int32> { 0 }, new List<Pass> { Original }, 0.0);

            HaulSequenceSplitter.Apply(Route, Grid);

            Assert.True(Route.OrderedPasses.Count >= 2);
            Double Moved = 0.0;
            foreach (Pass Pass in Route.OrderedPasses)
            {
                Moved += Pass.LoadBcy;
            }

            Assert.Equal((0.04 + 0.05 + 0.04) * Per, Moved, 6);
        }

        /// <summary>
        /// A cut that is already one sequence is not rebuilt.
        /// </summary>
        [Fact]
        public void Apply_LeavesOneConnectedRibbonAsTheSameHaul()
        {
            Grid Grid = MakeGrid();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 2), 0.04),
                    ((3, 2), 0.04),
                    ((4, 2), 0.04),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 6), 0.04),
                    ((3, 6), 0.04),
                    ((4, 6), 0.04),
                };
            Pass Original = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                0.12 * Grid.AreaM2 * Constants.M3_TO_CY,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Route Route = new Route(new List<Int32> { 0 }, new List<Pass> { Original }, 0.0);

            HaulSequenceSplitter.Apply(Route, Grid);

            Assert.Single(Route.OrderedPasses);
            Assert.Same(Original, Route.OrderedPasses[0]);
        }

        /// <summary>
        /// A haul whose booked load is not its cut names that haul and throws when the flag is on.
        /// </summary>
        [Fact]
        public void Verify_NamesTheHaulAndThrowsWhenTheLoadDoesNotMatchTheCut()
        {
            Grid Grid = MakeGrid();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 2), 0.20),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 6), 0.20),
                };
            // The booked load is not the soil on the cells. The check must not clamp it.
            Pass Pass = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                0.0,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            HaulBuilderResult Result = new HaulBuilderResult
            {
                Grid = Grid,
                Options = new HaulBuilderOptions(),
                Route = new Route(new List<Int32> { 0 }, new List<Pass> { Pass }, 0.0),
            };

            List<String> Failures = HaulCycleCheck.FindViolations(Result, Grid);
            Assert.Contains(Failures, Line => Line.Contains("Haul 1", StringComparison.Ordinal));

            Boolean Previous = HaulCycleCheck.ThrowOnViolation;
            HaulCycleCheck.ThrowOnViolation = true;
            try
            {
                InvalidOperationException Thrown = Assert.Throws<InvalidOperationException>(
                    () => HaulCycleCheck.Verify(Result, Grid));
                Assert.Contains("Haul 1", Thrown.Message, StringComparison.Ordinal);
            }
            finally
            {
                HaulCycleCheck.ThrowOnViolation = Previous;
            }
        }

        /// <summary>
        /// Builds a one-metre grid with compaction 1, so a metre of fill is a metre of cut.
        /// </summary>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid()
        {
            const Int32 Size = 20;
            Boolean[,] Valid = new Boolean[Size, Size];
            for (Int32 By = 0; By < Size; By += 1)
            {
                for (Int32 Bx = 0; Bx < Size; Bx += 1)
                {
                    Valid[By, Bx] = true;
                }
            }

            return new Grid(
                1.0,
                Size,
                Size,
                0.0,
                0.0,
                12,
                true,
                0.0,
                0.0,
                new Double[Size, Size],
                new Double[Size, Size],
                Valid,
                1.0,
                1.0,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }
    }
}

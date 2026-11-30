using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Several cut pieces stay on one haul until the blade-up between them passes the cap.
    /// </summary>
    public sealed class BladeUpHaulBudgetTests
    {
        /// <summary>
        /// A 14 m gap is under a 30 m cap, so both pieces stay on the haul that cut them.
        /// </summary>
        [Fact]
        public void Apply_KeepsPiecesInsideTheCapOnOneHaul()
        {
            Route Route = MakeRoute();
            Pass Original = Route.OrderedPasses[0];

            BladeUpHaulBudget.Report Report = BladeUpHaulBudget.Apply(
                Route,
                MakeGrid(),
                CapM: 30.0,
                BladeWidthM: 2.0,
                TurningCircleFt: 45.0);

            Assert.False(Report.Changed);
            Assert.Same(Original, Route.OrderedPasses[0]);
            Assert.True(Report.BladeUpM > 0.0);
            Assert.True(Report.BladeUpM <= 30.0);
        }

        /// <summary>
        /// A gap past the cap starts a second haul. The soil on the two hauls is the soil on the one.
        /// </summary>
        [Fact]
        public void Apply_SplitsWhenTheGapPassesTheCap()
        {
            Grid Grid = MakeGrid();
            Route Route = MakeRoute();
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            Double Before = 0.10 * Per;

            BladeUpHaulBudget.Report Report = BladeUpHaulBudget.Apply(
                Route,
                Grid,
                CapM: 5.0,
                BladeWidthM: 2.0,
                TurningCircleFt: 45.0);

            Assert.True(Report.Changed);
            Assert.Equal(2, Route.OrderedPasses.Count);
            Double Moved = 0.0;
            foreach (Pass Pass in Route.OrderedPasses)
            {
                Double CutBcy = 0.0;
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
                {
                    CutBcy += Entry.DepthM * Per;
                }

                Assert.Equal(CutBcy, Pass.LoadBcy, 6);
                Moved += Pass.LoadBcy;
            }

            Assert.Equal(Before, Moved, 6);
            Assert.Equal(1, Report.HaulsSplit);
        }

        /// <summary>
        /// Builds the two-piece haul the cap tests share.
        /// </summary>
        /// <returns>A route with one haul.</returns>
        private static Route MakeRoute()
        {
            Grid Grid = MakeGrid();
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 2), 0.05),
                    ((16, 2), 0.05),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 8), 0.05),
                    ((16, 8), 0.05),
                };
            Pass Original = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                0.10 * Per,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            // The cells are already in drive order. The cap must see that order.
            Original.RibbonOrder = true;
            return new Route(new List<Int32> { 0 }, new List<Pass> { Original }, 0.0);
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

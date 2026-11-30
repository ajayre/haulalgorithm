using System.Collections.Generic;

using HaulBuilder;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Minimum-length pads, the haul time gate, and speck handoff.
    /// </summary>
    public sealed class AreaCleanupTests
    {
        /// <summary>
        /// A cut cell on the run line joins the bulk trip when the bowl has room
        /// and the same trip can place that soil on its fill line.
        /// A cell on the next lane does not.
        /// </summary>
        [Fact]
        public void Extend_AbsorbsACellOnTheRunLine()
        {
            Grid Grid = MakeGrid();
            Double FillDepth = 0.04 / Grid.Compaction;
            Pass Trip = Passes.BuildPass(
                Grid,
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 5), 0.04),
                    ((3, 5), 0.04),
                    ((4, 5), 0.04),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 1), FillDepth),
                    ((3, 1), FillDepth),
                    ((4, 1), FillDepth),
                },
                1.0,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            List<Pass> Routes = new List<Pass> { Trip };
            List<HaulDeferredWork> Loose = new List<HaulDeferredWork>
            {
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (5, 5), 0, 0.04, 0.05, "test"),
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Fill, (5, 1), 0, FillDepth, 0.05, "test"),
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (5, 6), 0, 0.04, 0.05, "test"),
            };
            Int32 Extended = BulkRunExtender.Extend(Grid, Routes, Loose, 15.0, 1.0);
            Assert.Equal(2, Extended);
            Assert.Contains(Routes[0].CutCells, Entry => (Entry.Cell == (5, 5)) && (Entry.DepthM > 0.0));
            Assert.Contains(Routes[0].FillCells, Entry => (Entry.Cell == (5, 1)) && (Entry.DepthM > 0.0));
            Assert.DoesNotContain(Routes[0].CutCells, Entry => Entry.Cell == (5, 6));
        }

        /// <summary>
        /// A cell on the line stays loose when the bowl is already full.
        /// </summary>
        [Fact]
        public void Extend_LeavesACellTheBowlCannotHold()
        {
            Grid Grid = MakeGrid();
            Pass Trip = Passes.BuildPass(
                Grid,
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 5), 0.05),
                    ((3, 5), 0.05),
                    ((4, 5), 0.05),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 1), 0.05),
                    ((3, 1), 0.05),
                    ((4, 1), 0.05),
                },
                0.2,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double Load = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Trip.CutCells)
            {
                Load += Entry.DepthM * CutPer;
            }

            List<Pass> Routes = new List<Pass> { Trip };
            List<HaulDeferredWork> Loose = new List<HaulDeferredWork>
            {
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (5, 5), 0, 0.05, 0.05, "test"),
            };
            Int32 Extended = BulkRunExtender.Extend(Grid, Routes, Loose, Load, 1.0);
            Assert.Equal(0, Extended);
            Assert.DoesNotContain(Routes[0].CutCells, Entry => Entry.Cell == (5, 5));
        }

        /// <summary>
        /// A hole inside the run, a cell that steps off the heading, and a cell
        /// two steps past the end stay loose. Only the next cell on the line joins.
        /// </summary>
        [Fact]
        public void Extend_LengthensTheEndAndRefusesADetour()
        {
            Grid Grid = MakeGrid();
            Double FillDepth = 0.08 / Grid.Compaction;
            Pass Trip = Passes.BuildPass(
                Grid,
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 5), 0.02),
                    ((3, 5), 0.02),
                    ((4, 5), 0.02),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 1), FillDepth),
                    ((3, 1), FillDepth),
                    ((4, 1), FillDepth),
                },
                1.0,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            List<Pass> Routes = new List<Pass> { Trip };
            List<HaulDeferredWork> Detours = new List<HaulDeferredWork>
            {
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (3, 6), 0, 0.02, 0.02, "test"),
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (5, 6), 0, 0.02, 0.02, "test"),
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (6, 5), 0, 0.02, 0.02, "test"),
            };
            Assert.Equal(0, BulkRunExtender.Extend(Grid, Routes, Detours, 15.0, 1.0));
            List<HaulDeferredWork> Ends = new List<HaulDeferredWork>
            {
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (5, 5), 0, 0.02, 0.02, "test"),
                new HaulDeferredWork(HaulLaneBuilder.WorkKind.Cut, (1, 5), 0, 0.02, 0.02, "test"),
            };
            Assert.Equal(2, BulkRunExtender.Extend(Grid, Routes, Ends, 15.0, 1.0));
            Assert.Equal((1, 5), Routes[0].CutCells[0].Cell);
            Assert.Equal((5, 5), Routes[0].CutCells[Routes[0].CutCells.Count - 1].Cell);
        }

        /// <summary>
        /// Leftover rows long enough for two radii become one sweep. A cell with no fill partner is finished.
        /// </summary>
        [Fact]
        public void Sweep_BuildsALongLineAndFinishesTheRest()
        {
            Grid Grid = MakeGrid();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((0, 5), 0.04),
                    ((1, 5), 0.04),
                    ((2, 5), 0.04),
                    ((3, 5), 0.04),
                    ((4, 5), 0.04),
                    ((9, 8), 0.02),
                };
            // Fill depth is cut depth over compaction, so the row pairs exactly and nothing is left to haul the stray cell.
            Double FillDepth = 0.04 / Grid.Compaction;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((0, 1), FillDepth),
                    ((1, 1), FillDepth),
                    ((2, 1), FillDepth),
                    ((3, 1), FillDepth),
                    ((4, 1), FillDepth),
                };
            CleanupSweeps.Outcome Outcome = CleanupSweeps.Build(
                Grid,
                Cut,
                Fill,
                0.0,
                1.0,
                1.0,
                2,
                15.0);
            Assert.NotEmpty(Outcome.Passes);
            Assert.True(Outcome.Passes[0].RibbonOrder);
            Assert.Contains(Outcome.Passes[0].CutCells, Entry => (Entry.Cell == (0, 5)) && (Entry.DepthM > 0.0));
            Assert.Contains(Outcome.Finishing, Cell => (Cell.Bx == 9) && (Cell.By == 8));
        }

        /// <summary>
        /// A scrap whose fill is beyond reach, and not worth a separate trip, is not hauled alone.
        /// </summary>
        [Fact]
        public void PackCells_SkipsAHaulThatCostsMoreThanTheSoil()
        {
            Grid Grid = MakeGrid();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((0, 0), 0.02),
                };
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((9, 9), 0.02),
                };
            LeftoverPacker.CellPackResult Packed = LeftoverPacker.PackCells(
                Grid,
                Cut,
                Fill,
                15.0,
                5.0);
            Assert.Empty(Packed.Passes);
            Assert.NotEmpty(Packed.UnusedCut);
        }

        /// <summary>
        /// A route under one percent of the bowl, with every cell inside 25 mm, is handed to finishing.
        /// </summary>
        [Fact]
        public void Settle_HandsAShallowSpeckToFinishing()
        {
            Grid Grid = MakeGrid();
            Pass Speck = Passes.BuildPass(
                Grid,
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)> { ((1, 1), 0.010) },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)> { ((1, 2), 0.012) },
                0.01,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            List<Pass> Routes = new List<Pass> { Speck };
            Boolean Changed = SpeckSettler.Settle(Routes, Grid, 15.0, 5.0, 0.025);
            Assert.True(Changed);
            Assert.Single(Routes);
            Assert.True(Routes[0].Finishing);
            Assert.True(Routes[0].LoadBcy > 0.0);
        }

        /// <summary>
        /// Builds a flat 10 by 10 grid. Every cell is at target, so pads are available.
        /// </summary>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            )
        {
            const Int32 Size = 10;
            Boolean[,] Valid = new Boolean[Size, Size];
            Double[,] Existing = new Double[Size, Size];
            Double[,] Target = new Double[Size, Size];
            for (Int32 Row = 0; Row < Size; Row += 1)
            {
                for (Int32 Col = 0; Col < Size; Col += 1)
                {
                    Valid[Row, Col] = true;
                }
            }

            return new Grid(
                1.0,
                Size,
                Size,
                500000.0,
                4000000.0,
                12,
                true,
                0.0,
                0.0,
                Existing,
                Target,
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }
    }
}

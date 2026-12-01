using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The grade band is off by default and must not change a cell the finish tolerance already accepts.
    /// These checks stay on one cell so a full field run is not required.
    /// </summary>
    public sealed class GradeToleranceTests
    {
        /// <summary>
        /// A band of zero leaves the existing depth tests in charge.
        /// </summary>
        [Fact]
        public void BandOff_DoesNotRejectOrZero
            (
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.GradeToleranceMm = 0.0;
            using (SmallLoadRules.Push(Options))
            {
                Assert.False(GradeWork.BandIsOn);
                Assert.False(GradeWork.Reject(0, 0, 0.001));
                Double[,] Depth = new Double[1, 1];
                Depth[0, 0] = 0.020;
                GradeWork.ReleaseFinished(Depth);
                Assert.Equal(0.020, Depth[0, 0]);
            }
        }

        /// <summary>
        /// Twenty-five millimetres is done. Thirty millimetres is still a scraper cell.
        /// Equality sits on the done side, the same way the finish tolerance does.
        /// </summary>
        [Fact]
        public void BandOn_TreatsTheLineAsDone
            (
            )
        {
            using (PushBand(25.0))
            {
                Assert.False(GradeWork.IsScraperWork(0, 0, 0.010));
                Assert.False(GradeWork.IsScraperWork(0, 0, 0.025));
                Assert.True(GradeWork.IsScraperWork(0, 0, 0.030));
                Assert.True(GradeWork.Reject(0, 0, 0.010));
                Assert.False(GradeWork.Reject(0, 0, 0.030));
            }
        }

        /// <summary>
        /// A remainder inside the band is cleared. A remainder past it stays, at its full depth.
        /// </summary>
        [Fact]
        public void ReleaseFinished_ZerosInsideAndKeepsOutside
            (
            )
        {
            using (PushBand(25.0))
            {
                Double[,] Depth = new Double[1, 2];
                Depth[0, 0] = 0.020;
                Depth[0, 1] = 0.040;
                GradeWork.ReleaseFinished(Depth);
                Assert.Equal(0.0, Depth[0, 0]);
                Assert.Equal(0.040, Depth[0, 1]);
            }
        }

        /// <summary>
        /// A pan cell keeps the road tolerance. The open cell beside it uses the band.
        /// </summary>
        [Fact]
        public void RoadCell_KeepsTheRoadTolerance
            (
            )
        {
            Grid Grid = MakeGrid(1, 2, 0.0, 0.0);
            RoadPadSurface Surface = new RoadPadSurface(2, 1);
            Surface.PanM[0, 0] = 0.10;
            using (PushBand(25.0))
            {
                GradeWork.BindRoadTolerance(Grid, Surface, 0.010);
                Assert.True(GradeWork.IsScraperWork(0, 0, 0.012));
                Assert.False(GradeWork.IsScraperWork(0, 1, 0.012));
                Assert.False(GradeWork.IsScraperWork(0, 1, 0.025));
                Assert.True(GradeWork.IsScraperWork(0, 1, 0.030));
            }
        }

        /// <summary>
        /// Inside the band the ledger asks for nothing. Past the band it asks for the whole delta.
        /// With the band off, the finish tolerance is the line and the whole delta is still required.
        /// </summary>
        [Fact]
        public void Ledger_UsesTheBandAndKeepsTheFullDelta
            (
            )
        {
            Grid Inside = MakeGrid(1, 2, 0.020, 0.040);
            using (PushBand(25.0))
            {
                HaulWorkLedger Band = HaulWorkLedger.Build(Inside, 10.0);
                Assert.Equal(0.0, Band.RequiredCutDepthM[0, 0]);
                Assert.Equal(0.040, Band.RequiredCutDepthM[0, 1]);
            }

            Grid PastTolerance = MakeGrid(1, 1, 0.015, 0.0);
            using (PushBand(0.0))
            {
                HaulWorkLedger Plain = HaulWorkLedger.Build(PastTolerance, 10.0);
                Assert.Equal(0.015, Plain.RequiredCutDepthM[0, 0]);
            }
        }

        /// <summary>
        /// A point east of a one-cell mask is half a metre outside, on the east side.
        /// A point on the cell is not outside.
        /// </summary>
        [Fact]
        public void MetresOutside_NamesTheSide
            (
            )
        {
            Grid Grid = MakeGrid(1, 1, 0.0, 0.0);
            Assert.Equal(0.0, Grid.MetresOutside(0.5, 0.5, out String Inside));
            Assert.Equal(String.Empty, Inside);
            Double East = Grid.MetresOutside(1.5, 0.5, out String EastSide);
            Assert.Equal(0.5, East, 6);
            Assert.Equal("east", EastSide);
            Double North = Grid.MetresOutside(0.5, 1.5, out String NorthSide);
            Assert.Equal(0.5, North, 6);
            Assert.Equal("north", NorthSide);
        }

        /// <summary>
        /// Opens a grade-band scope. Zero leaves the band off.
        /// </summary>
        /// <param name="BandMm">Grade band in millimetres.</param>
        /// <returns>The scope to dispose.</returns>
        private static IDisposable PushBand
            (
            Double BandMm
            )
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.GradeToleranceMm = BandMm;
            return SmallLoadRules.Push(Options);
        }

        /// <summary>
        /// Builds a small all-valid grid. Existing ground sits above a zero target.
        /// </summary>
        /// <param name="Height">Rows.</param>
        /// <param name="Width">Columns.</param>
        /// <param name="FirstExistingM">Existing elevation of column 0, in metres.</param>
        /// <param name="SecondExistingM">Existing elevation of column 1 when the grid has one. Ignored for a single column.</param>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            Int32 Height,
            Int32 Width,
            Double FirstExistingM,
            Double SecondExistingM
            )
        {
            Boolean[,] Valid = new Boolean[Height, Width];
            Double[,] Existing = new Double[Height, Width];
            Double[,] Target = new Double[Height, Width];
            for (Int32 By = 0; By < Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    Valid[By, Bx] = true;
                    Existing[By, Bx] = Bx == 0 ? FirstExistingM : SecondExistingM;
                }
            }

            return new Grid(
                1.0,
                Width,
                Height,
                0.0,
                0.0,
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

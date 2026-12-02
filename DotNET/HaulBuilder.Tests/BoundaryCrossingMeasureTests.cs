using HaulBuilder;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Checks the boundary measurement on a mask small enough to count by hand.
    /// The published segments are not rewritten.
    /// </summary>
    public sealed class BoundaryCrossingMeasureTests
    {
        /// <summary>Cell size of the test mask, in metres.</summary>
        private const Double CELL_M = 10.0;

        /// <summary>
        /// A straight that crosses the north edge is ten metres outside, and the far end is ten metres out.
        /// </summary>
        [Fact]
        public void Measure_StraightPastTheNorthEdge_CountsTenMetres
            (
            )
        {
            Grid Field = MakeRow();
            LifecyclePlanner.Segment Transit = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Transit,
                false,
                new List<(Double X, Double Y)>
                {
                    (15.0, 15.0),
                    (15.0, 40.0),
                });
            BoundaryCrossingMeasure.GeometryReport Report = BoundaryCrossingMeasure.MeasureGeometry(
                Field,
                new List<LifecyclePlanner.Segment> { Transit },
                7.0 * Constants.FEET_TO_METERS);

            Assert.Equal(1, Report.CenterlineStretches);
            Assert.InRange(Report.CenterlineMetres, 9.8, 10.2);
            Assert.InRange(Report.CenterlineMaxMetres, 9.9, 10.1);
            Assert.Equal("north", Report.CenterlineMaxSide);
            Assert.Equal(1, Report.CenterlineHist[4]);
        }

        /// <summary>
        /// A cut along the north row stays inside the cells, and half of a 14 ft machine does not.
        /// The design cut on those five edge cells is the reported volume.
        /// </summary>
        [Fact]
        public void Measure_EdgeCutInsideTheCell_CountsFootprintAndDesignVolume
            (
            )
        {
            Grid Field = MakeRow();
            LifecyclePlanner.Segment Cut = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Cut,
                true,
                new List<(Double X, Double Y)>
                {
                    (5.0, 29.0),
                    (45.0, 29.0),
                });
            BoundaryCrossingMeasure.GeometryReport Report = BoundaryCrossingMeasure.MeasureGeometry(
                Field,
                new List<LifecyclePlanner.Segment> { Cut },
                7.0 * Constants.FEET_TO_METERS);

            Assert.Equal(0, Report.CenterlineStretches);
            Assert.True(Report.FootprintStretches >= 1);
            Assert.Equal(0, Report.BladeDownRunsCenterline);
            Assert.Equal(1, Report.BladeDownRunsFootprintOnly);
            Assert.Equal(5, Report.EdgeCells);
            Double Expected = 5.0 * 0.5 * (CELL_M * CELL_M) * Constants.M3_TO_CY;
            Assert.InRange(Report.EdgeCutBcy, Expected - 0.01, Expected + 0.01);
            Assert.Equal(2, Cut.Points.Count);
        }

        /// <summary>
        /// A blade-up leg whose ends are already outside cannot be replaced by an in-field connector.
        /// </summary>
        [Fact]
        public void Avoidance_BothEndsOutside_IsNotAvoidable
            (
            )
        {
            Grid Field = MakeRow();
            LifecyclePlanner.Segment Transit = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Transit,
                false,
                new List<(Double X, Double Y)>
                {
                    (15.0, 35.0),
                    (35.0, 35.0),
                });
            BoundaryCrossingMeasure.AvoidanceReport Report = BoundaryCrossingMeasure.MeasureAvoidance(
                Field,
                new List<LifecyclePlanner.Segment> { Transit },
                null,
                new List<Int32> { 0 });

            Assert.Equal(1, Report.Crossings);
            Assert.Equal(0, Report.Avoidable);
            Assert.Equal(1, Report.NotAvoidable);
            Assert.Contains("both ends are outside the mask", Report.Reasons.Keys.Single());
            Assert.Equal(2, Transit.Points.Count);
        }

        /// <summary>
        /// Five cells in a row, each 10 m. Existing ground is half a metre above the target.
        /// </summary>
        /// <returns>The mask.</returns>
        private static Grid MakeRow
            (
            )
        {
            const Int32 Width = 5;
            const Int32 Height = 3;
            Double[,] Existing = new Double[Height, Width];
            Double[,] Target = new Double[Height, Width];
            Boolean[,] Valid = new Boolean[Height, Width];
            for (Int32 By = 0; By < Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    Valid[By, Bx] = true;
                    Existing[By, Bx] = 1.0;
                    Target[By, Bx] = 0.5;
                }
            }

            return new Grid(
                CELL_M,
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

using HaulBuilder;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The forward in-field replacement. A segment is replaced, never removed.
    /// </summary>
    public sealed class WallSafeGuidanceTests
    {
        /// <summary>
        /// Consecutive segments must meet, and a heading change past the drivability allowance fails.
        /// </summary>
        [Fact]
        public void Continuity_MeetsWithinTheDrivabilityJoin()
        {
            List<LifecyclePlanner.Segment> Met = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (0.0, 0.0), (10.0, 0.0)),
                Lane(LifecyclePlanner.Phase.ExitCut, false, (10.0, 0.0), (12.0, 0.0)),
            };
            BoundaryCrossingMeasure.ContinuityReport Ok = BoundaryCrossingMeasure.MeasureContinuity(Met);
            Assert.Equal(0, Ok.Gaps);
            Assert.Equal(0, Ok.HeadingJumps);

            List<LifecyclePlanner.Segment> Gapped = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (0.0, 0.0), (10.0, 0.0)),
                Lane(LifecyclePlanner.Phase.ExitCut, false, (11.0, 0.0), (13.0, 0.0)),
            };
            Assert.True(BoundaryCrossingMeasure.MeasureContinuity(Gapped).Gaps > 0);

            List<LifecyclePlanner.Segment> Turned = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (0.0, 0.0), (10.0, 0.0)),
                Lane(LifecyclePlanner.Phase.ExitCut, false, (10.0, 0.0), (10.0, 4.0)),
            };
            Assert.True(BoundaryCrossingMeasure.MeasureContinuity(Turned).HeadingJumps > 0);
        }

        /// <summary>
        /// A connector that bulges outside the mask is replaced by a forward path that stays inside.
        /// The segment is not removed.
        /// </summary>
        [Fact]
        public void Connector_IsReplacedInsideTheFootprint()
        {
            Grid Field = MakeGrid(60, 40);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (8.0, 20.0), (12.0, 20.0)),
                Lane(LifecyclePlanner.Phase.Transit, false, (12.0, 20.0), (20.0, -6.0), (28.0, 20.0)),
                Lane(LifecyclePlanner.Phase.Cut, true, (28.0, 20.0), (32.0, 20.0)),
            };
            Int32 Count = Segments.Count;
            WallSafeGuidance.Report? Report = WallSafeGuidance.Apply(Segments, 6.0, 0.5, Field, 4.0 / 0.3048);
            Assert.NotNull(Report);
            Assert.Equal(Count, Segments.Count);
            Assert.True(Report!.ConnectorSegments > 0);
            foreach ((Double X, Double Y) Point in Segments[1].Points)
            {
                Assert.True(Point.Y >= 0.0);
            }

            BoundaryCrossingMeasure.GeometryReport Geometry = BoundaryCrossingMeasure.MeasureGeometry(Field, Segments, 2.0);
            Assert.Equal(0.0, Geometry.FootprintMetres);
            Assert.Equal(0, BoundaryCrossingMeasure.MeasureContinuity(Segments).Gaps);
        }

        /// <summary>
        /// A lane aimed at the wall is curved back until a forward connector can leave it.
        /// The cells the curve uncovers are reported. The lane segment stays.
        /// </summary>
        [Fact]
        public void EarlyTurn_CurvesTheLaneEnd()
        {
            Grid Field = MakeGrid(40, 40);
            // The lane runs into the corner, so its real end has no room for a forward connector.
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (10.0, 10.0), (38.0, 38.0)),
                Lane(LifecyclePlanner.Phase.Transit, false, (38.0, 38.0), (45.0, 45.0), (18.0, 28.0)),
                Lane(LifecyclePlanner.Phase.Fill, true, (18.0, 28.0), (14.0, 28.0)),
            };
            Int32 Count = Segments.Count;
            WallSafeGuidance.Report? Report = WallSafeGuidance.Apply(Segments, 6.0, 0.5, Field, 6.0 / 0.3048);
            Assert.NotNull(Report);
            Assert.Equal(Count, Segments.Count);
            Assert.True(Report!.CurvedCells.Count > 0);
            BoundaryCrossingMeasure.GeometryReport Geometry = BoundaryCrossingMeasure.MeasureGeometry(Field, Segments, 3.0);
            Assert.Equal(0.0, Geometry.FootprintMetres);
        }

        /// <summary>
        /// A lane running along the wall is shifted inward just enough for the footprint.
        /// </summary>
        [Fact]
        public void ParallelLane_ShiftsInward()
        {
            Grid Field = MakeGrid(50, 40);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (10.0, 1.5), (40.0, 1.5)),
            };
            WallSafeGuidance.Report? Report = WallSafeGuidance.Apply(Segments, 6.0, 0.5, Field, 4.0 / 0.3048);
            Assert.NotNull(Report);
            Assert.True(Report!.OffsetSegments > 0);
            Assert.True(Segments[0].Points[0].Y > 1.5);
            BoundaryCrossingMeasure.GeometryReport Geometry = BoundaryCrossingMeasure.MeasureGeometry(Field, Segments, 2.0);
            Assert.Equal(0.0, Geometry.CenterlineMetres);
            Assert.Equal(0.0, Geometry.FootprintMetres);
        }

        /// <summary>
        /// When no forward path fits, the existing centreline is kept and named.
        /// </summary>
        [Fact]
        public void ImpossibleConnector_KeepsThePathAndWarns()
        {
            Grid Field = MakeGrid(16, 16);
            List<(Double X, Double Y)> Bulge = new List<(Double X, Double Y)>
            {
                (8.0, 8.0),
                (8.0, -5.0),
                (8.0, 8.0),
            };
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Lane(LifecyclePlanner.Phase.Cut, true, (5.0, 8.0), (8.0, 8.0)),
                new LifecyclePlanner.Segment(LifecyclePlanner.Phase.Transit, false, new List<(Double X, Double Y)>(Bulge)),
                Lane(LifecyclePlanner.Phase.Cut, true, (8.0, 8.0), (5.0, 8.0)),
            };
            Int32 Count = Segments.Count;
            WallSafeGuidance.Report? Report = WallSafeGuidance.Apply(Segments, 40.0, 0.5, Field, 4.0);
            Assert.NotNull(Report);
            Assert.Equal(Count, Segments.Count);
            Assert.Contains(Segments[1].Points, Point => Point.Y < 0.0);
            Assert.True(Report!.Warnings > 0);
            Assert.Contains("no forward in-field path", Report.Issues[0].Warning, StringComparison.Ordinal);
        }

        /// <summary>A square valid field whose origin is (0, 0).</summary>
        /// <param name="Width">Cells on each side. The cell is one metre.</param>
        /// <param name="Height">Cells north.</param>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            Int32 Width,
            Int32 Height
            )
        {
            Boolean[,] Valid = new Boolean[Height, Width];
            for (Int32 By = 0; By < Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    Valid[By, Bx] = true;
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
                new Double[Height, Width],
                new Double[Height, Width],
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }

        /// <summary>One straight segment through the given points.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <param name="BladeDown">True for cut, fill, or grade.</param>
        /// <param name="Points">Centreline.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Lane
            (
            LifecyclePlanner.Phase Phase,
            Boolean BladeDown,
            params (Double X, Double Y)[] Points
            )
        {
            LifecyclePlanner.Segment Segment = new LifecyclePlanner.Segment(
                Phase,
                BladeDown,
                new List<(Double X, Double Y)>(Points));
            Segment.RouteNumber = 1;
            return Segment;
        }
    }
}

using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Hard-wall guidance keeps the published footprint inside the mask when leaving is forbidden.
    /// The haul list is not an input. Leave-on runs are not rewritten.
    /// </summary>
    public sealed class HardWallGuidanceTests
    {
        /// <summary>Full blade width whose half is 2 m.</summary>
        private const Double WIDTH_FT = 4.0 / 0.3048;

        /// <summary>Turning radius used by the curved-end and connector tests.</summary>
        private const Double RADIUS_M = 5.0;

        /// <summary>
        /// A lane parallel to the south wall is shifted north until the footprint is inside.
        /// The T12 measure is the check.
        /// </summary>
        [Fact]
        public void ParallelLane_ShiftsInward_FootprintStaysInside()
        {
            Grid Field = MakeGrid(1.0, 40, 40);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Work(LifecyclePlanner.Phase.Cut, (10.0, 1.0), (30.0, 1.0), 1),
            };
            Double BeforeY = Segments[0].Points[0].Y;

            HardWallGuidance.Report? Report = HardWallGuidance.Apply(
                Segments, RADIUS_M, 0.5, Field, WIDTH_FT);

            Assert.NotNull(Report);
            Assert.True(Segments[0].Points[0].Y > BeforeY + 0.5);
            BoundaryCrossingMeasure.GeometryReport Measured = BoundaryCrossingMeasure.MeasureGeometry(
                Field, Segments, 2.0);
            Assert.Equal(0.0, Measured.CenterlineMetres);
            Assert.Equal(0.0, Measured.FootprintMetres);
        }

        /// <summary>
        /// A blade-down lane aimed at the north wall turns on the turning circle before the wall.
        /// Cells the straight end covered and the arc does not are reported. The haul cells are not an input.
        /// </summary>
        [Fact]
        public void AngledLane_CurvesTheEndInsideTheWall()
        {
            Grid Field = MakeGrid(1.0, 40, 40);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Work(LifecyclePlanner.Phase.Cut, (12.0, 12.0), (18.0, 37.0), 3),
            };

            HardWallGuidance.Report? Report = HardWallGuidance.Apply(
                Segments, RADIUS_M, 0.5, Field, WIDTH_FT);

            Assert.NotNull(Report);
            Assert.True(Report!.CurvedCells.Count > 0);
            Assert.True(Segments[0].Points.Count > 2);
            BoundaryCrossingMeasure.GeometryReport Measured = BoundaryCrossingMeasure.MeasureGeometry(
                Field, Segments, 2.0);
            Assert.Equal(0.0, Measured.CenterlineMetres);
            Assert.Equal(0.0, Measured.FootprintMetres);
        }

        /// <summary>
        /// A blade-up connector that bulges outside the mask is replaced by an in-field path.
        /// </summary>
        [Fact]
        public void OutsideConnector_IsRebuiltInside()
        {
            Grid Field = MakeGrid(1.0, 40, 40);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Work(LifecyclePlanner.Phase.ExitCut, (10.0, 15.0), (16.0, 15.0), 2),
                new LifecyclePlanner.Segment(
                    LifecyclePlanner.Phase.Transit,
                    false,
                    new List<(Double X, Double Y)>
                    {
                        (16.0, 15.0),
                        (16.0, -8.0),
                        (16.0, 25.0),
                    }),
                Work(LifecyclePlanner.Phase.LineupFill, (16.0, 25.0), (22.0, 25.0), 2),
            };
            Segments[1].RouteNumber = 2;

            HardWallGuidance.Report? Report = HardWallGuidance.Apply(
                Segments, RADIUS_M, 0.5, Field, WIDTH_FT);

            Assert.NotNull(Report);
            BoundaryCrossingMeasure.GeometryReport Measured = BoundaryCrossingMeasure.MeasureGeometry(
                Field, Segments, 2.0);
            Assert.Equal(0.0, Measured.CenterlineMetres);
            Assert.Equal(0.0, Measured.FootprintMetres);
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                foreach ((Double X, Double Y) Point in Segment.Points)
                {
                    Assert.True(Point.Y >= 0.0);
                }
            }
        }

        /// <summary>
        /// A turn that cannot fit inside is not drawn outside. The warning names the route and a location.
        /// </summary>
        [Fact]
        public void ImpossibleConnector_WarnsAndDoesNotDrawOutside()
        {
            Grid Field = MakeGrid(1.0, 16, 16);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Work(LifecyclePlanner.Phase.ExitCut, (4.0, 8.0), (7.0, 8.0), 4),
                new LifecyclePlanner.Segment(
                    LifecyclePlanner.Phase.TurnToGrade,
                    false,
                    new List<(Double X, Double Y)>
                    {
                        (7.0, 8.0),
                        (-6.0, 8.0),
                        (7.0, 11.0),
                    }),
                Work(LifecyclePlanner.Phase.LineupGrade, (7.0, 11.0), (4.0, 11.0), 4),
            };
            Segments[1].RouteNumber = 4;

            // The turning circle is wider than the field, so no forward arc fits.
            HardWallGuidance.Report? Report = HardWallGuidance.Apply(
                Segments, 40.0, 0.5, Field, WIDTH_FT);

            Assert.NotNull(Report);
            Assert.True(Report!.Warnings > 0);
            Assert.Contains("Route 4", Report.Issues[0].Warning, StringComparison.Ordinal);
            BoundaryCrossingMeasure.GeometryReport Measured = BoundaryCrossingMeasure.MeasureGeometry(
                Field, Segments, 2.0);
            Assert.Equal(0.0, Measured.CenterlineMetres);
            Assert.Equal(0.0, Measured.FootprintMetres);
        }

        /// <summary>
        /// Leaving allowed leaves every point where the caller put it.
        /// </summary>
        [Fact]
        public void LeaveOn_DoesNotMoveThePath()
        {
            Grid Field = MakeGrid(1.0, 40, 40);
            List<(Double X, Double Y)> Line = new List<(Double X, Double Y)>
            {
                (10.0, 1.0),
                (30.0, 1.0),
            };
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Work(LifecyclePlanner.Phase.Cut, Line[0], Line[1], 1),
            };

            HardWallGuidance.Report? Report;
            using (LeaveField.Push(true))
            {
                Report = HardWallGuidance.Apply(Segments, RADIUS_M, 0.5, Field, WIDTH_FT);
            }

            Assert.Null(Report);
            Assert.Equal(Line[0], Segments[0].Points[0]);
            Assert.Equal(Line[1], Segments[0].Points[1]);
        }

        /// <summary>One straight work or lineup segment.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <param name="Route">1-based route.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Work
            (
            LifecyclePlanner.Phase Phase,
            (Double X, Double Y) From,
            (Double X, Double Y) To,
            Int32 Route
            )
        {
            Boolean Blade = (Phase == LifecyclePlanner.Phase.Cut)
                || (Phase == LifecyclePlanner.Phase.Fill)
                || (Phase == LifecyclePlanner.Phase.Grade);
            LifecyclePlanner.Segment Segment = new LifecyclePlanner.Segment(
                Phase,
                Blade,
                new List<(Double X, Double Y)> { From, To });
            Segment.RouteNumber = Route;
            return Segment;
        }

        /// <summary>Creates an all-valid field.</summary>
        /// <param name="GridM">Cell size in metres.</param>
        /// <param name="Width">Cells across.</param>
        /// <param name="Height">Cells down.</param>
        /// <returns>The field.</returns>
        private static Grid MakeGrid
            (
            Double GridM,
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
                GridM,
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
    }
}

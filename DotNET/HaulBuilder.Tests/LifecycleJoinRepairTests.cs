using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// A blade-up join that reverses or kinks is rebuilt tangent to the segments it meets.
    /// The work and lineup ends stay where they were.
    /// </summary>
    public sealed class LifecycleJoinRepairTests
    {
        /// <summary>Turning radius used by the repair and the check. Large enough to see a bulb.</summary>
        private const Double RADIUS_M = 10.0;

        /// <summary>
        /// A grade lineup that reverses the fill exit is a 180° jump.
        /// The repair inserts a turnaround the machine can drive, and leaves both straights put.
        /// </summary>
        [Fact]
        public void Apply_ReversingGradeLineup_BecomesTangent()
        {
            Grid Field = MakeGrid();
            List<(Double X, Double Y)> Exit = new List<(Double X, Double Y)>
            {
                (200.0, 200.0),
                (220.0, 200.0),
            };
            List<(Double X, Double Y)> GradeLine = new List<(Double X, Double Y)>
            {
                (220.0, 200.0),
                (200.0, 200.0),
            };
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Segment(LifecyclePlanner.Phase.ExitFill, Exit, 1),
                Segment(LifecyclePlanner.Phase.LineupGrade, GradeLine, 1),
            };
            LifecyclePlanner.Result Before = LifecycleOf(Segments);
            Assert.NotEmpty(DrivabilityCheck.Check(Before, RADIUS_M));

            LifecycleJoinRepair.Apply(Segments, RADIUS_M, Field);

            Assert.Equal(3, Segments.Count);
            Assert.Equal(LifecyclePlanner.Phase.TurnToGrade, Segments[1].Phase);
            Assert.Equal(Exit, Segments[0].Points);
            Assert.Equal(GradeLine, Segments[2].Points);
            Assert.Empty(DrivabilityCheck.Check(LifecycleOf(Segments), RADIUS_M));
        }

        /// <summary>
        /// The production radius still turns a same-point reversal around in a field the size of the fast-suite fixture.
        /// </summary>
        [Fact]
        public void Apply_ReversalOnASmallField_StaysTangent()
        {
            Grid Field = MakeGrid(3.0, 30, 30);
            Double Radius = 45.0 * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Segment(
                    LifecyclePlanner.Phase.ExitFill,
                    new List<(Double X, Double Y)> { (40.0, 45.0), (50.0, 45.0) },
                    1),
                Segment(
                    LifecyclePlanner.Phase.LineupGrade,
                    new List<(Double X, Double Y)> { (50.0, 45.0), (40.0, 45.0) },
                    1),
            };

            LifecycleJoinRepair.Apply(Segments, Radius, Field);

            Assert.Equal(3, Segments.Count);
            Assert.Empty(DrivabilityCheck.Check(LifecycleOf(Segments), Radius));
        }

        /// <summary>
        /// A join already inside the allowance is not given an extra connector.
        /// </summary>
        [Fact]
        public void Apply_AlignedStraights_StayAsTheyAre()
        {
            Grid Field = MakeGrid();
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Segment(
                    LifecyclePlanner.Phase.ExitCut,
                    new List<(Double X, Double Y)> { (200.0, 200.0), (210.0, 200.0) },
                    1),
                Segment(
                    LifecyclePlanner.Phase.LineupFill,
                    new List<(Double X, Double Y)> { (210.0, 200.0), (220.0, 200.0) },
                    1),
            };
            List<(Double X, Double Y)> First = new List<(Double X, Double Y)>(Segments[0].Points);
            List<(Double X, Double Y)> Second = new List<(Double X, Double Y)>(Segments[1].Points);

            LifecycleJoinRepair.Apply(Segments, RADIUS_M, Field);

            Assert.Equal(2, Segments.Count);
            Assert.Equal(First, Segments[0].Points);
            Assert.Equal(Second, Segments[1].Points);
            Assert.Empty(DrivabilityCheck.Check(LifecycleOf(Segments), RADIUS_M));
        }

        /// <summary>Builds a lifecycle result around the segments the check reads.</summary>
        /// <param name="Segments">Segments in drive order.</param>
        /// <returns>The lifecycle.</returns>
        private static LifecyclePlanner.Result LifecycleOf
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            return new LifecyclePlanner.Result(true, Segments, 0, 1.0, String.Empty);
        }

        /// <summary>Builds one tagged segment.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <param name="Points">Centreline.</param>
        /// <param name="RouteNumber">1-based haul.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Segment
            (
            LifecyclePlanner.Phase Phase,
            List<(Double X, Double Y)> Points,
            Int32 RouteNumber
            )
        {
            LifecyclePlanner.Segment Built = new LifecyclePlanner.Segment(Phase, false, Points);
            Built.RouteNumber = RouteNumber;
            return Built;
        }

        /// <summary>Creates a large all-valid field so a turning-circle bulb has room.</summary>
        /// <returns>The field.</returns>
        private static Grid MakeGrid()
        {
            return MakeGrid(20.0, 50, 40);
        }

        /// <summary>
        /// A connector the join repair did not rebuild still counts when it leaves the mask.
        /// A cut on the same centreline does not. That is the Current lineup path.
        /// </summary>
        [Fact]
        public void NoteLifecycle_CountsEveryLeavingConnector
            (
            )
        {
            Grid Field = MakeGrid();
            LifecyclePlanner.Segment Transit = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Transit,
                false,
                new List<(Double X, Double Y)>
                {
                    (10.0, 10.0),
                    (-10.0, 10.0),
                });
            Transit.RouteNumber = 4;
            LifecyclePlanner.Segment Cut = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Cut,
                true,
                new List<(Double X, Double Y)>
                {
                    (10.0, 10.0),
                    (-10.0, 10.0),
                });
            Cut.RouteNumber = 4;
            LeaveFieldMeasure.Begin();
            LeaveFieldMeasure.NoteLifecycle(
                Field,
                new List<LifecyclePlanner.Segment> { Transit, Cut });

            Assert.Equal(1, LeaveFieldMeasure.CurrentReport.ConnectorCount);
            Assert.True(LeaveFieldMeasure.CurrentReport.OutsideMetres > 0.0);
            Assert.Equal(4, LeaveFieldMeasure.CurrentReport.FarthestRoute);
        }

        /// <summary>Creates an all-valid field of the given cell size.</summary>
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

using System;
using System.Collections.Generic;

using HaulBuilder;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Objective penalties. Zero keeps the old accept tests. A positive turn
    /// penalty refuses a choice whose machine-time saving does not cover it.
    /// </summary>
    public sealed class PlanObjectiveTests
    {
        /// <summary>
        /// A packed fragment that saves more drive time than it costs is kept
        /// when the penalties are zero, and refused when the turn charge exceeds that saving.
        /// </summary>
        [Fact]
        public void Packing_StaysAtZero_AndRefusesWhenTheTurnCostsMoreThanTheSaving()
        {
            Assert.True(PlanObjective.PackingPays(10.0, 20.0));
            Assert.False(PlanObjective.PackingPays(20.0, 20.0));

            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Optimization.TurnPenaltyS = 40.0;
            using (SmallLoadRules.Push(Options))
            {
                // 10 s of extra driving was worth a 20 s allowance. The turn charge is 40 s.
                Assert.False(PlanObjective.PackingPays(10.0, 20.0));
            }

            Assert.True(PlanObjective.PackingPays(10.0, 20.0));
        }

        /// <summary>
        /// One cut, one carry, one spread, the turnaround, and the grade return
        /// are not charged. Two extra cut runs are two extra turns and two extra runs.
        /// A connector sampled outside the mask is counted once.
        /// </summary>
        [Fact]
        public void Measure_CountsTurnsBeyondTheCanonicalCycle()
        {
            Grid Grid = MakeGrid();
            Pass Trip = new Pass(
                new List<((Int32, Int32), Double)>(),
                new List<((Int32, Int32), Double)>(),
                10.0,
                1.0,
                (0.0, 0.0),
                (1.0, 0.0),
                (2.0, 0.0),
                (3.0, 0.0));
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Segment(LifecyclePlanner.Phase.Cut, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Transit, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Cut, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Transit, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Cut, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Transit, 1, Outside()),
                Segment(LifecyclePlanner.Phase.Fill, 1, Inside()),
                Segment(LifecyclePlanner.Phase.TurnToGrade, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Grade, 1, Inside()),
                Segment(LifecyclePlanner.Phase.Transit, 1, Inside()),
            };
            HaulBuilderResult Result = new HaulBuilderResult
            {
                Grid = Grid,
                Options = new HaulBuilderOptions
                {
                    ScraperCapacityLcy = 20.0,
                    SwellFactor = 1.0,
                },
                Route = new Route(new List<Int32> { 0 }, new List<Pass> { Trip }, 0.0),
                LifecycleGuidance = new LifecyclePlanner.Result(true, Segments, 0, 0.0, String.Empty),
                Metrics = new HaulAnalysisMetrics
                {
                    DeterministicHours = 1.5,
                },
            };

            PlanObjective.Report Row = PlanObjective.Measure(Result, 10.0, 0.0, 0.0);

            Assert.Equal(1, Row.Routes);
            Assert.Equal(1.5, Row.MachineHours, 3);
            Assert.Equal(2, Row.ExtraTurns);
            Assert.Equal(2, Row.ExtraRuns);
            Assert.Equal(1, Row.OutsideConnectors);
            // Two extra turns at 10 s is 20 s, which is 20/3600 hours.
            Assert.Equal(20.0 / 3600.0, Row.ComplexityHours, 6);
            Assert.Equal(Row.MachineHours + Row.ComplexityHours, Row.ObjectiveHours, 6);
        }

        /// <summary>One lifecycle segment on a route.</summary>
        /// <param name="Phase">Phase.</param>
        /// <param name="RouteNumber">One-based route.</param>
        /// <param name="Points">Centerline.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Segment
            (
            LifecyclePlanner.Phase Phase,
            Int32 RouteNumber,
            List<(Double X, Double Y)> Points
            )
        {
            LifecyclePlanner.Segment Built = new LifecyclePlanner.Segment(Phase, false, Points);
            Built.RouteNumber = RouteNumber;
            return Built;
        }

        /// <summary>A point inside the test field.</summary>
        /// <returns>Two samples in cell (1, 1).</returns>
        private static List<(Double X, Double Y)> Inside()
        {
            return new List<(Double X, Double Y)>
            {
                (500001.2, 4000001.2),
                (500001.8, 4000001.2),
            };
        }

        /// <summary>A point outside the test field.</summary>
        /// <returns>Two samples far from the grid.</returns>
        private static List<(Double X, Double Y)> Outside()
        {
            return new List<(Double X, Double Y)>
            {
                (0.0, 0.0),
                (1.0, 0.0),
            };
        }

        /// <summary>A 10 m square field.</summary>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid()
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

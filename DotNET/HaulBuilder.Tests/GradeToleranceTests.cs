using System;
using System.Collections.Generic;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The grade tolerance is the only line between scraper work and the land plane.
    /// A haul with cut and no drawn dump is named, even when the cut is small.
    /// </summary>
    public sealed class GradeToleranceTests
    {
        /// <summary>
        /// A cell inside the band is not a hit. A cell past it still is.
        /// </summary>
        [Fact]
        public void IsScraperWork_UsesTheGradeTolerance()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Optimization.GradeToleranceMm = 25.0;
            using (SmallLoadRules.Push(Options))
            {
                Assert.False(GradeWork.IsScraperWork(0.010));
                Assert.False(GradeWork.IsScraperWork(0.025));
                Assert.True(GradeWork.IsScraperWork(0.030));
                Double[,] Depth = new Double[1, 2];
                Depth[0, 0] = 0.020;
                Depth[0, 1] = 0.040;
                GradeWork.ReleaseFinished(Depth);
                Assert.Equal(0.0, Depth[0, 0]);
                Assert.Equal(0.040, Depth[0, 1]);
            }

            // No scope keeps the old dust test, so a direct search is unchanged.
            Assert.True(GradeWork.IsScraperWork(0.010));
        }

        /// <summary>
        /// Within the band is the land plane. Past the band, and not on a haul, is residue.
        /// </summary>
        [Fact]
        public void Measure_SplitsTheLandPlaneFromUnplannedScraperWork()
        {
            Grid Grid = MakeGrid();
            Grid.Existing[0, 0] = 0.020;
            Grid.Target[0, 0] = 0.0;
            Grid.Existing[0, 1] = 0.080;
            Grid.Target[0, 1] = 0.0;
            GradeRemainder.Report Report = GradeRemainder.Measure(Grid, new List<Pass>(), 25.0);
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            Assert.Equal(0.020 * Per, Report.LandPlaneCutBcy, 6);
            Assert.Equal(0.0, Report.LandPlaneFillBcy, 6);
            Assert.Equal(1, Report.LandPlaneCells);
            Assert.Equal(20.0, Report.MaxDeviationMm, 3);
            Assert.True(Report.MaxDeviationMm <= 25.0);
            Assert.Equal(0.080 * Per, Report.ResidueCutBcy, 6);
            Assert.Equal(1, Report.ResidueCells);
        }

        /// <summary>
        /// A haul under the fraction is dropped. A finishing pass is not a scraper load.
        /// </summary>
        [Fact]
        public void Drop_UnpublishesAHaulBelowTheMinimumLoad()
        {
            Pass Short = MakePass(1.0);
            Pass Kept = MakePass(10.0);
            Pass Plane = MakePass(0.01);
            Plane.Finishing = true;
            Route Route = new Route(
                new List<Int32> { 0, 1, 2 },
                new List<Pass> { Short, Kept, Plane },
                0.0);
            Int32 Removed = MinimumLoadGate.Drop(Route, BowlBcy: 15.0, Fraction: 0.25, GradeToleranceM: 0.0);
            Assert.Equal(1, Removed);
            Assert.Equal(2, Route.OrderedPasses.Count);
            Assert.Same(Kept, Route.OrderedPasses[0]);
            Assert.Same(Plane, Route.OrderedPasses[1]);
            Assert.Equal(0, MinimumLoadGate.Drop(Route, BowlBcy: 15.0, Fraction: 0.0, GradeToleranceM: 0.0));
        }

        /// <summary>
        /// A minimum load of zero still refuses a haul whose cut is inside the grade tolerance.
        /// </summary>
        [Fact]
        public void Drop_RemovesAHaulWithNoCutAboveTheGradeTolerance()
        {
            Pass Dust = MakePass(0.0);
            Dust.CutCells = Cells(0.001);
            Route Route = new Route(
                new List<Int32> { 0 },
                new List<Pass> { Dust },
                0.0);
            Int32 Removed = MinimumLoadGate.Drop(Route, BowlBcy: 15.0, Fraction: 0.0, GradeToleranceM: 0.025);
            Assert.Equal(1, Removed);
            Assert.Empty(Route.OrderedPasses);
        }

        /// <summary>
        /// Fill cells that were never driven do not count as a dump.
        /// The small cut is named too, because the band used to hide it.
        /// </summary>
        [Fact]
        public void FindViolations_NamesACutThatWasNeverDumped()
        {
            Grid Grid = MakeGrid();
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            Pass Small = MakePass(0.02 * Per);
            Small.CutCells = Cells(0.02);
            Small.FillCells = Cells(0.02);
            Pass Open = MakePass(0.20 * Per);
            Open.CutCells = Cells(0.20);
            Open.FillCells = Cells(0.20);
            HaulBuilderResult Result = new HaulBuilderResult
            {
                Grid = Grid,
                Options = new HaulBuilderOptions
                {
                    ScraperCapacityLcy = 20.0,
                    SwellFactor = 1.3,
                },
                Route = new Route(
                    new List<Int32> { 0, 1 },
                    new List<Pass> { Small, Open },
                    0.0),
                LifecycleGuidance = new LifecyclePlanner.Result(
                    true,
                    new List<LifecyclePlanner.Segment>
                    {
                        CutSegment(1),
                        CutSegment(2),
                    },
                    0,
                    1.0,
                    String.Empty),
            };
            List<String> Failures = HaulCycleCheck.FindViolations(Result, Grid);
            Assert.Contains(Failures, Line => Line.Contains("Haul 1: cut") && Line.Contains("has no dump"));
            Assert.Contains(Failures, Line => Line.Contains("Haul 2: cut") && Line.Contains("has no dump"));
            Assert.DoesNotContain(Failures, Line => Line.Contains("dumped volume"));
        }

        /// <summary>
        /// A drawn fill is a dump. Matching cut and fill stay quiet.
        /// </summary>
        [Fact]
        public void FindViolations_AcceptsAHaulWhoseDumpWasDrawn()
        {
            Grid Grid = MakeGrid();
            Double Per = Grid.AreaM2 * Constants.M3_TO_CY;
            Pass Haul = MakePass(0.20 * Per);
            Haul.CutCells = Cells(0.20);
            Haul.FillCells = Cells(0.20);
            LifecyclePlanner.Segment Cut = CutSegment(1);
            LifecyclePlanner.Segment Fill = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Fill,
                true,
                new List<(Double X, Double Y)> { (0.0, 0.0), (1.0, 0.0) });
            Fill.RouteNumber = 1;
            HaulBuilderResult Result = new HaulBuilderResult
            {
                Grid = Grid,
                Options = new HaulBuilderOptions
                {
                    ScraperCapacityLcy = 20.0,
                    SwellFactor = 1.3,
                },
                Route = new Route(
                    new List<Int32> { 0 },
                    new List<Pass> { Haul },
                    0.0),
                LifecycleGuidance = new LifecyclePlanner.Result(
                    true,
                    new List<LifecyclePlanner.Segment> { Cut, Fill },
                    0,
                    1.0,
                    String.Empty),
            };
            List<String> Failures = HaulCycleCheck.FindViolations(Result, Grid);
            Assert.Empty(Failures);
        }

        /// <summary>
        /// One cut segment on the numbered haul.
        /// </summary>
        /// <param name="Number">One-based haul number.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment CutSegment
            (
            Int32 Number
            )
        {
            LifecyclePlanner.Segment Segment = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Cut,
                true,
                new List<(Double X, Double Y)> { (0.0, 0.0), (1.0, 0.0) });
            Segment.RouteNumber = Number;
            return Segment;
        }

        /// <summary>
        /// One cell at the given depth.
        /// </summary>
        /// <param name="DepthM">Depth in metres.</param>
        /// <returns>The cell list.</returns>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            (
            Double DepthM
            )
        {
            return new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
            {
                ((0, 0), DepthM),
            };
        }

        /// <summary>
        /// A haul booked at the given load, with no cells yet.
        /// </summary>
        /// <param name="LoadBcy">Booked load.</param>
        /// <returns>The haul.</returns>
        private static Pass MakePass
            (
            Double LoadBcy
            )
        {
            return new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                LoadBcy,
                0.0,
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0));
        }

        /// <summary>
        /// A one-metre grid. Compaction is 1, so a metre of fill is a metre of cut.
        /// </summary>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid()
        {
            const Int32 Size = 2;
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

namespace HaulBuilder.Tests
{
    /// <summary>
    /// The finishing rules: the job-sized cost limit, the late cost check, the per-acre stop,
    /// deep spots, the drag coverage, and the loaded detour limit.
    /// </summary>
    public sealed class FinishStopTests
    {
        private const Double BOWL_BCY = 20.0 / 1.3;

        /// <summary>Every rule is off by default, so a finish plan does not move.</summary>
        [Fact]
        public void Rules_AreOffByDefault()
        {
            HaulOptimizationOptions Rules = new HaulBuilderOptions().Optimization;
            Assert.False(Rules.ScaleCostBaseline);
            Assert.False(Rules.FinishDragPass);
            Assert.Equal(0.0, Rules.LateCostRatio);
            Assert.Equal(0.0, Rules.StopHaulingBcyPerAcre);
            Assert.Equal(0.0, Rules.DeepSpotMm);
            Assert.Equal(0.0, Rules.MaxLoadedDetourRatio);
            Assert.False(FinishStop.IsOn(Rules));
        }

        /// <summary>A large field keeps 500 trips. A small one gets a limit it can reach.</summary>
        [Theory]
        [InlineData(46642.0, 500)]
        [InlineData(1018.8, 33)]
        [InlineData(100.0, 10)]
        [InlineData(0.0, 500)]
        public void CostBaseline_FollowsTheJob(Double CutBcy, Int32 Expected)
        {
            Assert.Equal(Expected, FinishStop.CostBaselineTrips(CutBcy, BOWL_BCY));
        }

        /// <summary>The dear scrap is left, and the residual shows the soil it would have moved.</summary>
        [Fact]
        public void Choose_LeavesTheDearHaul()
        {
            Grid Grid = FlatGrid();
            List<Pass> Passes = new List<Pass> { Haul(1, 10, 10.0), Haul(2, 11, 10.0), Haul(3, 12, 0.2) };
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Optimization.LateCostRatio = 3.0;
            Double[,] Left = FinishStop.ResidualM(Grid, Array.Empty<Pass>(), null, AddRoadStage: false);
            FinishStop.Choice Choice = FinishStop.Choose(
                Passes, Seconds(150.0, 160.0, 200.0), Left, Grid, null, Options);
            Assert.Equal(new[] { 3 }, Choice.Hauls);
            Assert.Equal(0.03, Left[3, 3], 9);
            Assert.Equal(-0.03, Left[3, 12], 9);
        }

        /// <summary>A haul stays when leaving it would pass the per-acre limit.</summary>
        [Fact]
        public void Choose_StopsAtThePerAcreLimit()
        {
            Grid Grid = FlatGrid();
            List<Pass> Passes = new List<Pass> { Haul(1, 10, 10.0), Haul(2, 11, 10.0), Haul(3, 12, 0.2) };
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Optimization.LateCostRatio = 3.0;
            Options.Optimization.StopHaulingBcyPerAcre = 0.001;
            Double[,] Left = FinishStop.ResidualM(Grid, Array.Empty<Pass>(), null, AddRoadStage: false);
            Assert.Empty(FinishStop.Choose(
                Passes, Seconds(150.0, 160.0, 200.0), Left, Grid, null, Options).Hauls);
        }

        /// <summary>A haul stays when leaving it would leave a deep spot.</summary>
        [Fact]
        public void Choose_KeepsAHaulThatClosesADeepSpot()
        {
            Grid Grid = FlatGrid();
            List<Pass> Passes = new List<Pass> { Haul(1, 10, 10.0), Haul(2, 11, 10.0), Haul(3, 12, 0.2) };
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Optimization.LateCostRatio = 3.0;
            Options.Optimization.DeepSpotMm = 20.0;
            Double[,] Left = FinishStop.ResidualM(Grid, Array.Empty<Pass>(), null, AddRoadStage: false);
            Assert.Empty(FinishStop.Choose(
                Passes, Seconds(150.0, 160.0, 200.0), Left, Grid, null, Options).Hauls);
        }

        /// <summary>A hole deeper than the limit is hauled until it is inside it, even past the packing reach.</summary>
        [Fact]
        public void DeepTrips_CloseADeepHole()
        {
            Grid Grid = FlatGrid();
            Double[,] Left = FinishStop.ResidualM(Grid, Array.Empty<Pass>(), null, AddRoadStage: false);
            for (Int32 Col = 1; Col <= 8; Col += 1)
            {
                Left[4, Col] = 0.06;
            }

            Left[4, 38] = -0.20;
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Optimization.DeepSpotMm = 90.0;
            List<Pass> Trips = FinishStop.DeepTrips(Left, Grid, Options);
            Assert.NotEmpty(Trips);
            Assert.True(Left[4, 38] >= -0.0901, "left " + Left[4, 38]);
            Assert.Equal(0, FinishStop.DeepLeft(Left, 0.0901).Cells);
        }

        /// <summary>The coverage carries a high into a low, moves the same yards on both sides, and skips the road.</summary>
        [Fact]
        public void DragPass_CarriesHighsIntoLows()
        {
            Grid Grid = FlatGrid();
            Double[,] Left = FinishStop.ResidualM(Grid, Array.Empty<Pass>(), null, AddRoadStage: false);
            Left[3, 6] = 0.03;
            Left[3, 9] = -0.02;
            Left[5, 5] = 0.05;
            Boolean[,] Blocked = new Boolean[Grid.Height, Grid.Width];
            Blocked[5, 5] = true;
            DragPass Drag = Assert.IsType<DragPass>(DragPass.Plan(Left, Blocked, Grid, 0.005, new HaulBuilderOptions()));
            Pass Work = Assert.IsType<Pass>(Drag.Work);
            Double Cut = Work.CutCells.Sum(Entry => Entry.DepthM);
            Double Fill = Work.FillCells.Sum(Entry => Entry.DepthM) * Grid.Compaction;
            Assert.Equal(Cut, Fill, 9);
            Assert.Equal(0.02, Work.FillCells.Sum(Entry => Entry.DepthM), 9);
            Assert.DoesNotContain(Work.CutCells, Entry => (Entry.Cell.Bx == 5) && (Entry.Cell.By == 5));
            Assert.True(Work.Finishing && Work.IsDragCoverage);
            Assert.True((Drag.Hours > 0.0) && (Drag.DistanceM > 0.0));
        }

        /// <summary>The detour limit refuses a loop to a nearby piece, and is silent when it is off.</summary>
        [Fact]
        public void DetourLimit_RefusesALoopToANearbyPiece()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            using (SmallLoadRules.Push(Options))
            {
                Assert.True(BladeUpCap.Allows(0.0, 102.0, StraightM: 7.7));
            }

            Options.Optimization.MaxLoadedDetourRatio = 3.0;
            using (SmallLoadRules.Push(Options))
            {
                Assert.False(BladeUpCap.Allows(0.0, 102.0, StraightM: 7.7, CountDecline: false));
                Assert.True(BladeUpCap.Allows(0.0, 102.0, StraightM: 40.0, CountDecline: false));
                Assert.True(BladeUpCap.Allows(0.0, 45.0, StraightM: 2.0, CountDecline: false));
            }
        }

        /// <summary>A ratio below one would refuse a haul at the median price.</summary>
        [Theory]
        [InlineData(0.5, 0.0)]
        [InlineData(0.0, 0.5)]
        [InlineData(-1.0, 0.0)]
        public void Engine_RejectsARatioBelowOne(Double Late, Double Detour)
        {
            String Path = System.IO.Path.GetTempFileName();
            try
            {
                HaulBuilderOptions Options = new HaulBuilderOptions { AgdPath = Path };
                Options.Optimization.LateCostRatio = Late;
                Options.Optimization.MaxLoadedDetourRatio = Detour;
                Assert.Throws<ArgumentOutOfRangeException>(() => new HaulBuilderEngine().Run(Options));
            }
            finally
            {
                File.Delete(Path);
            }
        }

        private static Dictionary<Int32, Double> Seconds(params Double[] Values)
        {
            Dictionary<Int32, Double> Output = new Dictionary<Int32, Double>();
            for (Int32 Index = 0; Index < Values.Length; Index += 1)
            {
                Output[Index + 1] = Values[Index];
            }

            return Output;
        }

        private static Pass Haul(Int32 Row, Int32 FillCol, Double LoadBcy)
        {
            return new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)> { ((3, Row), 0.03) },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)> { ((FillCol, Row), 0.03) },
                LoadBcy, 10.0, (0.0, 0.0), (0.0, 0.0), (0.0, 0.0), (0.0, 0.0));
        }

        private static Grid FlatGrid()
        {
            const Int32 HEIGHT = 8;
            const Int32 WIDTH = 40;
            Boolean[,] Valid = new Boolean[HEIGHT, WIDTH];
            for (Int32 By = 0; By < HEIGHT; By += 1)
            {
                for (Int32 Bx = 0; Bx < WIDTH; Bx += 1)
                {
                    Valid[By, Bx] = true;
                }
            }

            return new Grid(
                2.5908, WIDTH, HEIGHT, 0.0, 0.0, 12, true, 0.0, 0.0,
                new Double[HEIGHT, WIDTH], new Double[HEIGHT, WIDTH], Valid,
                1.3, 1.2, 61.0, new List<List<(Double X, Double Y)>>());
        }
    }
}

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Route bowls start empty and end empty. A route that cannot spread on its
    /// planned fill dumps the rest on the nearest low of that same route.
    /// </summary>
    public sealed class RouteSoilBalanceTests
    {
        /// <summary>
        /// Verifies an unbalanced route is reported with its stage, source, and the route that last held the soil.
        /// </summary>
        [Fact]
        public void Check_NamesStageSourceAndLastRoute()
        {
            Grid Grid = MakeGrid(0.0);
            Pass Pass = MakePass(
                (2, 2),
                0.05,
                (2, 4),
                0.01);
            Pass.Stage = HaulStage.ThinCut;
            Pass.SoilSource = RouteSoilSource.Packing;
            Pass.LastTouchedRoute = 4;
            List<RouteSoilIssue> Issues = RouteSoilBalance.Check(
                new List<Pass> { Pass },
                Grid);

            Assert.Single(Issues);
            Assert.Equal(1, Issues[0].RouteNumber);
            Assert.Equal(HaulStage.ThinCut, Issues[0].Stage);
            Assert.Equal(RouteSoilSource.Packing, Issues[0].Source);
            Assert.Equal(4, Issues[0].LastTouchedRoute);
            Assert.Contains("stage thin-cut", Issues[0].Warning, StringComparison.Ordinal);
            Assert.Contains("source packing", Issues[0].Warning, StringComparison.Ordinal);
            Assert.Contains("last touched by route 4", Issues[0].Warning, StringComparison.Ordinal);
        }

        /// <summary>
        /// Verifies leftover cut is spread on the route's own fill, not carried to another route.
        /// </summary>
        [Fact]
        public void CloseBowls_SpreadsRemainderOnTheSameRoute()
        {
            Grid Grid = MakeGrid(0.20);
            Pass Pass = MakePass(
                (2, 2),
                0.04,
                (2, 4),
                0.01);
            List<Pass> Passes = new List<Pass> { Pass };
            Double Before = Pass.FillCells[0].DepthM;

            RouteSoilBalance.CloseBowls(Passes, Grid);

            Assert.Single(Passes);
            Assert.Empty(RouteSoilBalance.Check(Passes, Grid));
            Assert.True(Passes[0].FillCells[0].DepthM > Before + 0.01);
            Assert.Equal((2, 4), Passes[0].FillCells[0].Cell);
        }

        /// <summary>
        /// Verifies a route with nothing in the bowl is not left as fill only.
        /// </summary>
        [Fact]
        public void CloseBowls_DropsAFillOnlyRoute()
        {
            Grid Grid = MakeGrid(0.20);
            (Double X, Double Y) At = Grid.CellCenterXy(1, 1);
            Pass FillOnly = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((1, 1), 0.03),
                },
                0.0,
                0.0,
                At,
                At,
                At,
                At);
            List<Pass> Passes = new List<Pass> { FillOnly };

            RouteSoilBalance.CloseBowls(Passes, Grid);

            Assert.Empty(Passes);
        }

        /// <summary>
        /// Verifies a cut with no planned fill is re-planned on the nearest low inside that route.
        /// </summary>
        [Fact]
        public void CloseBowls_ReplansFillBesideTheCut()
        {
            Grid Grid = MakeGrid(0.20);
            (Double X, Double Y) At = Grid.CellCenterXy(2, 2);
            Pass CutOnly = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((2, 2), 0.04),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                0.0,
                0.0,
                At,
                At,
                At,
                At);
            List<Pass> Passes = new List<Pass> { CutOnly };

            RouteSoilBalance.CloseBowls(Passes, Grid);

            Assert.Single(Passes);
            Assert.NotEmpty(Passes[0].FillCells);
            Assert.Empty(RouteSoilBalance.Check(Passes, Grid));
            (Int32 Bx, Int32 By) Fill = Passes[0].FillCells[0].Cell;
            Assert.NotEqual((2, 2), Fill);
            Assert.True(Math.Max(Math.Abs(Fill.Bx - 2), Math.Abs(Fill.By - 2)) <= 1);
        }

        /// <summary>
        /// Verifies soil that packing moved keeps the route that last held it, and the receiver stays balanced.
        /// </summary>
        [Fact]
        public void GiveRemainder_MovesTheCutAndKeepsTheDonor()
        {
            Grid Grid = MakeGrid(0.20);
            Pass Receiver = MakePass(
                (1, 1),
                0.04,
                (1, 3),
                0.04 / 1.2);
            (Double X, Double Y) At = Grid.CellCenterXy(4, 4);
            Pass Orphan = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((4, 4), 0.02),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                0.0,
                0.0,
                At,
                At,
                At,
                At);
            Orphan.LastTouchedRoute = 2;
            Orphan.SoilSource = RouteSoilSource.Packing;
            List<Pass> Receivers = new List<Pass> { Receiver };

            RouteSoilBalance.GiveRemainder(
                Receivers,
                new List<Pass> { Orphan },
                Grid);
            RouteSoilBalance.CloseBowls(Receivers, Grid);

            Assert.Single(Receivers);
            Assert.Contains(Receiver.CutCells, Entry => Entry.Cell == (4, 4));
            Assert.Equal(2, Receiver.LastTouchedRoute);
            Assert.Empty(RouteSoilBalance.Check(Receivers, Grid));
        }

        /// <summary>
        /// Verifies a route under one percent of the bowl is flagged, and a full route is not.
        /// </summary>
        [Fact]
        public void FindTinyLoads_FlagsACutUnderOnePercentOfTheBowl()
        {
            Grid Grid = MakeGrid(0.0);
            Pass Tiny = MakePass((2, 2), 0.001, (2, 4), 0.001);
            Pass Full = MakePass((3, 2), 0.20, (3, 4), 0.20);
            List<RouteSoilIssue> Issues = RouteSoilBalance.FindTinyLoads(
                new List<Pass> { Tiny, Full },
                Grid,
                15.0);

            Assert.Single(Issues);
            Assert.Equal(1, Issues[0].RouteNumber);
            Assert.True(Issues[0].TinyLoad);
            Assert.Contains("under 1% of the bowl", Issues[0].Warning, StringComparison.Ordinal);
            Assert.Empty(RouteSoilBalance.Check(new List<Pass> { Tiny }, Grid));
        }

        /// <summary>
        /// Verifies a one-cell cut with no guidance stroke is still drawn.
        /// </summary>
        [Fact]
        public void DrawMissingCutFragments_DrawsAShortCut()
        {
            Grid Grid = MakeGrid(0.0);
            Pass Pass = MakePass(
                (3, 3),
                0.02,
                (3, 5),
                0.02);
            List<List<(Double X, Double Y)>> Lines = Render.MissingCutFragmentPolylines(
                new List<GuidancePoint>(),
                new List<Pass> { Pass },
                Grid);

            Assert.Single(Lines);
            Assert.Equal(2, Lines[0].Count);
            Double Dx = Lines[0][1].X - Lines[0][0].X;
            Double Dy = Lines[0][1].Y - Lines[0][0].Y;
            Assert.Equal(Grid.GridSizeM, Math.Sqrt((Dx * Dx) + (Dy * Dy)), 6);
        }

        /// <summary>
        /// Builds a small valid grid. Positive fill depth is target minus existing.
        /// </summary>
        /// <param name="FillDepthM">How far the design sits above the ground, in metres.</param>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            Double FillDepthM
            )
        {
            const Int32 SIZE = 8;
            Boolean[,] Valid = new Boolean[SIZE, SIZE];
            Double[,] Existing = new Double[SIZE, SIZE];
            Double[,] Target = new Double[SIZE, SIZE];
            for (Int32 By = 0; By < SIZE; By += 1)
            {
                for (Int32 Bx = 0; Bx < SIZE; Bx += 1)
                {
                    Valid[By, Bx] = true;
                    Existing[By, Bx] = 0.0;
                    Target[By, Bx] = FillDepthM;
                }
            }

            return new Grid(
                1.0,
                SIZE,
                SIZE,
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

        /// <summary>
        /// Builds one route with a single cut cell and a single fill cell.
        /// </summary>
        /// <param name="Cut">Cut cell.</param>
        /// <param name="CutDepthM">Cut depth in metres.</param>
        /// <param name="Fill">Fill cell.</param>
        /// <param name="FillDepthM">Fill depth in metres.</param>
        /// <returns>The route.</returns>
        private static Pass MakePass
            (
            (Int32 Bx, Int32 By) Cut,
            Double CutDepthM,
            (Int32 Bx, Int32 By) Fill,
            Double FillDepthM
            )
        {
            Grid Grid = MakeGrid(0.0);
            (Double X, Double Y) CutAt = Grid.CellCenterXy(Cut.Bx, Cut.By);
            (Double X, Double Y) FillAt = Grid.CellCenterXy(Fill.Bx, Fill.By);
            return new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    (Cut, CutDepthM),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    (Fill, FillDepthM),
                },
                0.0,
                0.0,
                CutAt,
                CutAt,
                FillAt,
                FillAt);
        }
    }
}

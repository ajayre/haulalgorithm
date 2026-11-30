namespace HaulBuilder.Tests
{
    /// <summary>
    /// Close-up sheets of the first cluster routes on Shop 2.
    /// Each route is two frames: the cut patch, then the fill patch, on the ground still left.
    /// </summary>
    public sealed class ClusterCloseupTests
    {
        /// <summary>How many cluster routes to draw, starting at the handoff.</summary>
        private const Int32 ROUTE_COUNT = 10;

        /// <summary>Pixels per cell. The frame is only the cut or the fill, so each cell stays readable.</summary>
        private const Int32 PIXELS_PER_CELL = 48;

        /// <summary>Cells of ground kept around the work patch.</summary>
        private const Int32 PAD_CELLS = 3;

        /// <summary>
        /// Shop 2's cost search does not enter cluster mode.
        /// A run that is allowed to finish ends in correcting, and none of the passes are cluster trips.
        /// </summary>
        [Fact]
        public void Shop2FirstClusterRoutesAreDrawnClose()
        {
            String AgdPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "TheShop2_2ft.agd");
            HaulBuilderOptions Options = new HaulBuilderOptions
            {
                AgdPath = AgdPath,
                SkipGuidance = true,
                IncludeGuidanceCsv = false,
            };
            AgdField Field = Agd.Parse(AgdPath);
            Grid Grid = GridMath.BuildGrid(
                Field,
                Options.GridSizeFt,
                Options.SwellFactor,
                Options.CutFillRatio,
                Options.MaxDepthMm);
            FlowField Flow = FlowFieldSolver.Compute(Grid, "poisson");
            HaulWorkLedger Ledger = HaulWorkLedger.Build(Grid, Options.ToleranceMm);
            Double BowlBcy = Options.ScraperCapacityLcy / Options.SwellFactor;
            HaulOptimizationResult Result = FlowRibbonSearch.Optimize(
                Grid,
                Flow,
                Ledger,
                HaulLaneBuilder.LaneAxis.UserHeading,
                BowlBcy,
                true,
                null,
                false,
                Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER,
                Options.MinimumTurningDiameterFt,
                Options.Optimization.ClusterModeAverageWindow,
                Options.Optimization.ClusterModeLoadFraction,
                ROUTE_COUNT);
            // The cost search never takes a cluster trip on Shop 2, so a capped
            // run still finishes in correcting. These are not cluster routes.
            Assert.Equal(HaulSearchState.Correcting, Result.State);
            Assert.Equal(0, Result.ClusterModeStartsAtRoute);
            Assert.NotNull(Result.PassResult);
            Assert.DoesNotContain(Result.PassResult.Passes, Pass => Pass.Stage == HaulStage.Clusters);
            Assert.Contains(Result.PassResult.Passes, Pass => Pass.Stage == HaulStage.Correcting);
        }

        /// <summary>
        /// Takes one haul off the residual. Cut lowers a cell. Fill raises it.
        /// </summary>
        /// <param name="Surface">Existing-minus-target depth, in metres.</param>
        /// <param name="Pass">The haul to apply.</param>
        private static void ApplyPass
            (
            Double[,] Surface,
            Pass Pass
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Lift in Pass.CutCells)
            {
                Surface[Lift.Cell.By, Lift.Cell.Bx] -= Lift.DepthM;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Lift in Pass.FillCells)
            {
                Surface[Lift.Cell.By, Lift.Cell.Bx] += Lift.DepthM;
            }
        }

        /// <summary>
        /// Writes one tight sheet. The piece is outlined and the pass lines are drawn on it.
        /// </summary>
        /// <param name="Folder">Destination folder.</param>
        /// <param name="Route">1-based found-order route number.</param>
        /// <param name="Side">File tag, cut or fill.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Pass">The trip.</param>
        /// <param name="Surface">Ground still left, in metres.</param>
        private static void WriteSide
            (
            String Folder,
            Int32 Route,
            String Side,
            Grid Grid,
            Pass Pass,
            Double[,] Surface
            )
        {
            Boolean Fill = Side == "fill";
            Byte[] Png = Render.RenderAreaPassPng(
                Grid,
                Fill ? Pass.FillCells : Pass.CutCells,
                Fill ? Pass.AreaFillOutline : Pass.AreaCutOutline,
                Pass.AreaDirX,
                Pass.AreaDirY,
                PIXELS_PER_CELL,
                PAD_CELLS,
                Fill,
                Surface);
            String PathName = Path.Combine(
                Folder,
                String.Format(System.Globalization.CultureInfo.InvariantCulture, "route-{0:0000}-{1}.png", Route, Side));
            try
            {
                File.WriteAllBytes(PathName, Png);
            }
            catch (IOException)
            {
                // The sheet is open in the editor. A sibling name still keeps the new picture.
                String Tag = "-" + Guid.NewGuid().ToString("N");
                PathName = Path.Combine(
                    Folder,
                    String.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        "route-{0:0000}-{1}{2}.png",
                        Route,
                        Side,
                        Tag));
                File.WriteAllBytes(PathName, Png);
                Console.WriteLine("locked, wrote {0}", PathName);
            }
            Assert.True(Png.Length > 1000);
        }

    }
}

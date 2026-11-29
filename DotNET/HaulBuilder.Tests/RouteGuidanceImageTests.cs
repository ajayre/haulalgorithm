using System.Collections.Generic;
using System.Globalization;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Verifies sequential route guidance PNG generation.
    /// </summary>
    public sealed class RouteGuidanceImageTests
    {
        /// <summary>
        /// Verifies the first N routes each receive one pair PNG key.
        /// </summary>
        [Fact]
        public void RouteGuidanceImageCount_EmitsOnePngPerRoute
            (
            )
        {
            String AgdPath = CreateMinimalAgd();
            try
            {
                const Int32 Requested = 3;
                HaulBuilderOptions Options = new HaulBuilderOptions
                {
                    AgdPath = AgdPath,
                    RouteGuidanceImageCount = Requested,
                    // Tiny fixture runs are shorter than production half-equipment length.
                    MinimumWorkLengthFt = 2.0,
                };
                Options.Optimization.EnableCycleChainOptimization = false;
                Options.Optimization.EnableRouteConsolidation = false;
                Options.Optimization.PairRefinementRounds = 0;
                Options.Optimization.RouteReorderWindow = 0;

                HaulBuilderResult Result = new HaulBuilderEngine().Run(Options);
                Int32 RouteCount = Result.Route?.OrderedPasses.Count ?? 0;
                Int32 Expected = Math.Min(Requested, RouteCount);

                for (Int32 RouteNumber = 1; RouteNumber <= Expected; RouteNumber += 1)
                {
                    String Key = String.Format(
                        CultureInfo.InvariantCulture,
                        "pair_{0:D4}",
                        RouteNumber);
                    Assert.True(Result.PngBytesByName.ContainsKey(Key));
                    Assert.NotEmpty(Result.PngBytesByName[Key]);
                }

                Assert.False(Result.PngBytesByName.ContainsKey("pair_0004"));
            }
            finally
            {
                File.Delete(AgdPath);
            }
        }

        /// <summary>
        /// A later sheet is painted on the ground the earlier load already moved.
        /// The cell that load cut is on grade; the same cell on the first sheet is still cut.
        /// </summary>
        [Fact]
        public void Sheet_PaintsTheGroundLeftAfterEarlierLoads()
        {
            const Int32 SIZE = 8;
            const Int32 PIXELS = 24;
            const Int32 CELL = 6;
            Grid Grid = MakeSheetGrid(SIZE, 0.20);
            Double[,] Later = RouteSheetGround.Before(
                Grid,
                new List<Pass> { CutPass(CELL, CELL, 0.20) },
                2);
            Assert.InRange(Later[CELL, CELL], -1e-9, 1e-9);
            Assert.InRange(Later[0, 0], 0.19, 0.21);

            LifecyclePlanner.Segment Cut = new LifecyclePlanner.Segment(
                LifecyclePlanner.Phase.Cut,
                true,
                new List<(Double X, Double Y)>
                {
                    Grid.CellCenterXy(0, 0),
                    Grid.CellCenterXy(1, 0),
                });
            Cut.RouteNumber = 1;
            LifecyclePlanner.Result Lifecycle = new LifecyclePlanner.Result(
                true,
                new List<LifecyclePlanner.Segment> { Cut },
                0,
                1.0,
                "");

            Byte[] First = Render.RenderConsecutiveRouteSequencePng(
                Lifecycle,
                Grid,
                1,
                1,
                0.2,
                PIXELS,
                PadCells: SIZE,
                Surface: RouteSheetGround.Survey(Grid));
            Byte[] Second = Render.RenderConsecutiveRouteSequencePng(
                Lifecycle,
                Grid,
                1,
                1,
                0.2,
                PIXELS,
                PadCells: SIZE,
                Surface: Later);

            // Cell centre in the scaled sheet. The path sits on the opposite corner.
            Int32 PixelX = (Int32)Math.Round(((CELL + 0.5) * PIXELS), MidpointRounding.AwayFromZero);
            Int32 PixelY = (Int32)Math.Round(((SIZE - (CELL + 0.5)) * PIXELS), MidpointRounding.AwayFromZero);
            Rgba32 Untouched = PixelAt(First, PixelX, PixelY);
            Rgba32 Moved = PixelAt(Second, PixelX, PixelY);
            Assert.True(Untouched.R > Untouched.G);
            Assert.True(Moved.G > Moved.R);
        }

        /// <summary>
        /// Recorded cut comes off, recorded fill goes on, and a cell outside the grid is ignored.
        /// </summary>
        [Fact]
        public void Apply_TakesTheCutOffAndPlacesTheFill()
        {
            Grid Grid = MakeSheetGrid(4, 0.20);
            Double[,] Ground = RouteSheetGround.Survey(Grid);
            Ground[1, 1] = -0.30;
            Pass Pass = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((0, 0), 0.20),
                    ((99, 99), 1.0),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((1, 1), 0.20),
                },
                0.0,
                0.0,
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0));
            RouteSheetGround.Apply(Ground, Pass);
            Assert.InRange(Ground[0, 0], -1e-9, 1e-9);
            Assert.InRange(Ground[1, 1], -0.11, -0.09);
            Assert.InRange(Ground[2, 2], 0.19, 0.21);
        }

        /// <summary>
        /// One cut cell, deep enough to leave the red side of the palette.
        /// </summary>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <param name="DepthM">Depth taken, metres.</param>
        /// <returns>A pass that only cuts that cell.</returns>
        private static Pass CutPass
            (
            Int32 Bx,
            Int32 By,
            Double DepthM
            )
        {
            return new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((Bx, By), DepthM),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                0.0,
                0.0,
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0));
        }

        /// <summary>
        /// Square field whose survey sits <paramref name="CutM"/> above target.
        /// </summary>
        /// <param name="Size">Cells on a side.</param>
        /// <param name="CutM">Existing-minus-target, metres.</param>
        /// <returns>An all-valid grid.</returns>
        private static Grid MakeSheetGrid
            (
            Int32 Size,
            Double CutM
            )
        {
            Double[,] Existing = new Double[Size, Size];
            Double[,] Target = new Double[Size, Size];
            Boolean[,] Valid = new Boolean[Size, Size];
            for (Int32 By = 0; By < Size; By += 1)
            {
                for (Int32 Bx = 0; Bx < Size; Bx += 1)
                {
                    Existing[By, Bx] = CutM;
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
                Existing,
                Target,
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }

        /// <summary>
        /// One pixel from a haul-sheet PNG.
        /// </summary>
        /// <param name="Png">PNG bytes.</param>
        /// <param name="X">Column.</param>
        /// <param name="Y">Row.</param>
        /// <returns>The pixel.</returns>
        private static Rgba32 PixelAt
            (
            Byte[] Png,
            Int32 X,
            Int32 Y
            )
        {
            using Image<Rgba32> Image = SixLabors.ImageSharp.Image.Load<Rgba32>(Png);
            return Image[X, Y];
        }

        /// <summary>
        /// Writes a tiny balanced AGD sufficient for a fast guidance smoke run.
        /// </summary>
        /// <returns>Path to a temporary AGD file.</returns>
        private static String CreateMinimalAgd
            (
            )
        {
            String PathValue = Path.Combine(
                Path.GetTempPath(),
                "haulbuilder_routeguidance_"
                    + Guid.NewGuid().ToString("N")
                    + ".agd");
            List<String> Lines = new List<String>
            {
                "Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments",
                "40.0, -93.0, 100.0,,,0MB,",
            };
            for (Int32 Row = 0; Row < 24; Row += 1)
            {
                for (Int32 Col = 0; Col < 24; Col += 1)
                {
                    Double Lat = 40.0 + (Row * 0.00003);
                    Double Lon = -93.0 + (Col * 0.00003);
                    Double Exist = 100.0 + ((Col < 12) ? 0.1 : -0.1);
                    Double Prop = 100.0;
                    Double CutFill = Prop - Exist;
                    Lines.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0:F8}, {1:F8}, {2:F3}, {3:F3}, {4:F3}, 3GRD, ",
                        Lat,
                        Lon,
                        Exist,
                        Prop,
                        CutFill));
                }
            }

            File.WriteAllText(PathValue, String.Join("\n", Lines) + "\n");
            return PathValue;
        }
    }
}

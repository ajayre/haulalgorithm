using System.Security.Cryptography;
using System.Text;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Checks the plan fingerprint and the end-surface roughness without running a field.
    /// </summary>
    public sealed class PlanReportTests
    {
        /// <summary>
        /// A checkerboard of plus and minus 10 mm scores a 20 mm roughness and no cell beyond a 10 mm tolerance.
        /// </summary>
        [Fact]
        public void CheckerboardRoughnessIsTheNeighbourStep
            (
            )
        {
            Grid Grid = SquareGrid();
            Grid.Existing[0, 0] = 10.010;
            Grid.Existing[0, 1] = 9.990;
            Grid.Existing[1, 0] = 9.990;
            Grid.Existing[1, 1] = 10.010;
            EndSurfaceReport Report = EndSurfaceReport.Measure(Grid, Passes: null, ToleranceMm: 10.0, BowlBcy: 15.0);
            Assert.Equal(4, Report.ValidCells);
            Assert.Equal(0, Report.OnGradeCells);
            Assert.Equal(4, Report.LandPlaneCells);
            Assert.Equal(0, Report.CellsBeyondTolerance);
            Assert.Equal(0, Report.CellsBeyond25Mm);
            Assert.Equal(0, Report.CellsBeyond61Mm);
            Assert.Equal(10.0, Report.RmsDeviationMm, 6);
            Assert.Equal(10.0, Report.MaxAbsDeviationMm, 6);
            Assert.Equal(20.0, Report.RoughnessMm, 6);
            Assert.Equal(4, Report.NeighborPairs);
            Assert.Equal(4, Report.OnGradeCells + Report.LandPlaneCells + Report.ResidueBeyondToleranceCells);
        }

        /// <summary>
        /// Cells past the tolerance are residue, not land plane.
        /// </summary>
        [Fact]
        public void CellsPastTheToleranceAreResidue
            (
            )
        {
            Grid Grid = SquareGrid();
            Grid.Existing[0, 0] = 10.010;
            Grid.Existing[0, 1] = 9.990;
            Grid.Existing[1, 0] = 9.990;
            Grid.Existing[1, 1] = 10.010;
            EndSurfaceReport Report = EndSurfaceReport.Measure(Grid, Passes: null, ToleranceMm: 5.0, BowlBcy: 0.0);
            Assert.Equal(4, Report.CellsBeyondTolerance);
            Assert.Equal(0, Report.LandPlaneCells);
            Assert.True(Report.ResidueBeyondToleranceBcy > 0.0);
        }

        /// <summary>
        /// Applying a cut moves that cell onto the design and changes the fingerprint when the stage changes.
        /// </summary>
        [Fact]
        public void FingerprintFollowsStageAndCellOrder
            (
            )
        {
            Grid Grid = SquareGrid();
            Pass Trip = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((0, 0), 0.010),
                    ((1, 0), 0.020),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                0.0,
                0.0,
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0));
            String First = PlanFingerprint.Compute(new List<Pass> { Trip }, Grid);
            Pass Reordered = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>
                {
                    ((1, 0), 0.020),
                    ((0, 0), 0.010),
                },
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                0.0,
                0.0,
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0),
                (0.0, 0.0));
            String Second = PlanFingerprint.Compute(new List<Pass> { Reordered }, Grid);
            Trip.Stage = HaulStage.Clusters;
            String Third = PlanFingerprint.Compute(new List<Pass> { Trip }, Grid);
            Assert.Equal(64, First.Length);
            Assert.Equal(First, First.ToLowerInvariant());
            Assert.NotEqual(First, Second);
            Assert.NotEqual(First, Third);
            Assert.Equal(Second, PlanFingerprint.Compute(new List<Pass> { CopyAtStage(Reordered, HaulStage.Flow) }, Grid));
        }

        /// <summary>
        /// An empty haul list has one stable hash, and a file hash matches SHA-256 of its bytes.
        /// </summary>
        [Fact]
        public void EmptyPlanAndFileHashAreStable
            (
            )
        {
            String Empty = PlanFingerprint.Compute(Passes: null, Grid: null);
            Assert.Equal(Empty, PlanFingerprint.Compute(new List<Pass>(), null));
            String Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "haul-fingerprint-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(Path, "abc", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                String Hashed = PlanFingerprint.HashFile(Path);
                String Expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("abc"))).ToLowerInvariant();
                Assert.Equal(Expected, Hashed);
            }
            finally
            {
                if (File.Exists(Path))
                {
                    File.Delete(Path);
                }
            }
        }

        /// <summary>
        /// A short plan writes the build commit, the AGD hash, the fingerprint, and the roughness.
        /// </summary>
        [Fact]
        public void TraceHeaderCarriesIdentityAndRoughness
            (
            )
        {
            String Agd = SampleField();
            Assert.True(File.Exists(Agd), "Missing sample field: " + Agd);
            String Folder = Path.Combine(Path.GetTempPath(), "haul-plan-report-" + Guid.NewGuid().ToString("N"));
            String TracePath = Path.Combine(Folder, "trace.txt");
            Directory.CreateDirectory(Folder);
            try
            {
                HaulBuilderResult Result = new HaulBuilderEngine().Run(new HaulBuilderOptions
                {
                    AgdPath = Agd,
                    EnableDebugTrace = true,
                    DebugTracePath = TracePath,
                    SkipHaulPlan = true,
                    IncludeGuidanceCsv = false,
                });
                String Text = File.ReadAllText(TracePath);
                Assert.Contains("Build commit: " + PlanFingerprint.BuildCommit, Text);
                Assert.Contains("AGD SHA-256: " + PlanFingerprint.HashFile(Agd), Text);
                Assert.Contains("Plan fingerprint: " + Result.PlanFingerprint, Text);
                Assert.Contains("Roughness:", Text);
                Assert.NotNull(Result.EndSurface);
                Assert.True(Result.EndSurface.ValidCells > 0);
                Assert.Equal(64, Result.PlanFingerprint.Length);
            }
            finally
            {
                if (Directory.Exists(Folder))
                {
                    Directory.Delete(Folder, true);
                }
            }
        }

        /// <summary>
        /// The predicted AGD keeps the source benchmark and writes the design into the proposed column.
        /// </summary>
        [Fact]
        public void PredictedAgdKeepsBenchmarksAndWritesDesign
            (
            )
        {
            String Folder = Path.Combine(Path.GetTempPath(), "haul-predicted-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            String Source = Path.Combine(Folder, "source.agd");
            String Dest = Path.Combine(Folder, "predicted.agd");
            try
            {
                File.WriteAllText(
                    Source,
                    "Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments\n"
                    + "36.00000000, -90.00000000, 30.000,,,0BM1,\n"
                    + "36.10000000, -90.10000000, 10.000, 10.000, 0.000, 3GRD,\n",
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                Grid Grid = SquareGrid();
                HaulBuilderResult Result = new HaulBuilderResult
                {
                    Options = new HaulBuilderOptions
                    {
                        AgdPath = Source,
                    },
                    Grid = Grid,
                };
                EndSurfaceReport.WriteAgd(Result, Dest);
                String Text = File.ReadAllText(Dest);
                Assert.Contains("0BM1", Text);
                Assert.Contains("3GRD", Text);
                Assert.Contains("scraper-done", Text);
                Assert.Equal(4, CountCode(Text, "3GRD"));
            }
            finally
            {
                if (Directory.Exists(Folder))
                {
                    Directory.Delete(Folder, true);
                }
            }
        }

        /// <summary>
        /// Each grid row's comment is scraper-done, land plane, residue not planned, or road.
        /// Benchmarks stay ahead of the 3GRD rows and keep the source comment.
        /// </summary>
        [Fact]
        public void PredictedAgdCommentsNameTheStatus
            (
            )
        {
            String Folder = Path.Combine(Path.GetTempPath(), "haul-status-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            String Source = Path.Combine(Folder, "source.agd");
            String Dest = Path.Combine(Folder, "predicted.agd");
            try
            {
                File.WriteAllText(
                    Source,
                    "Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments\n"
                    + "36.00000000, -90.00000000, 30.000,,,0BM1, bench\n",
                    new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                Grid Grid = SquareGrid();
                Grid.Existing[0, 1] = 10.005;
                Grid.Existing[1, 0] = 10.040;
                RoadPadSurface Roads = new RoadPadSurface(2, 2);
                Roads.PanM[0, 0] = 0.02;
                HaulBuilderResult Result = new HaulBuilderResult
                {
                    Options = new HaulBuilderOptions
                    {
                        AgdPath = Source,
                        ToleranceMm = 10.0,
                    },
                    Grid = Grid,
                    RoadPads = Roads,
                };
                EndSurfaceReport.WriteAgd(Result, Dest);
                String Text = File.ReadAllText(Dest);
                Assert.StartsWith(
                    "Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments",
                    Text.TrimStart());
                Int32 Bench = Text.IndexOf("0BM1", StringComparison.Ordinal);
                Int32 GridRow = Text.IndexOf("3GRD", StringComparison.Ordinal);
                Assert.True(Bench > 0);
                Assert.True(GridRow > Bench);
                Assert.Contains("bench", Text);
                Assert.Contains("3GRD, road", Text);
                Assert.Contains("3GRD, land plane", Text);
                Assert.Contains("3GRD, residue not planned", Text);
                Assert.Contains("3GRD, scraper-done", Text);
            }
            finally
            {
                if (Directory.Exists(Folder))
                {
                    Directory.Delete(Folder, true);
                }
            }
        }

        /// <summary>
        /// Counts rows whose code column is the given text.
        /// </summary>
        /// <param name="Text">AGD text.</param>
        /// <param name="Code">Code to count.</param>
        /// <returns>How many rows carry that code.</returns>
        private static Int32 CountCode
            (
            String Text,
            String Code
            )
        {
            Int32 Count = 0;
            String[] Lines = Text.Split('\n');
            for (Int32 Index = 0; Index < Lines.Length; Index += 1)
            {
                if (Lines[Index].Contains(Code, StringComparison.Ordinal))
                {
                    Count += 1;
                }
            }

            return Count;
        }

        /// <summary>
        /// Copies a trip at a chosen stage so the original can be hashed again.
        /// </summary>
        /// <param name="Source">Trip to copy.</param>
        /// <param name="Stage">Stage stored on the copy.</param>
        /// <returns>A new pass with the same cells.</returns>
        private static Pass CopyAtStage
            (
            Pass Source,
            HaulStage Stage
            )
        {
            Pass Copy = new Pass(
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Source.CutCells),
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Source.FillCells),
                Source.LoadBcy,
                Source.HaulDistanceM,
                Source.CutStartXy,
                Source.CutEndXy,
                Source.FillStartXy,
                Source.FillEndXy);
            Copy.Stage = Stage;
            return Copy;
        }

        /// <summary>
        /// A two-by-two field at unit spacing, every cell valid and on grade 10 m.
        /// </summary>
        /// <returns>The grid.</returns>
        private static Grid SquareGrid
            (
            )
        {
            Double[,] Existing = new Double[2, 2];
            Double[,] Target = new Double[2, 2];
            Boolean[,] Valid = new Boolean[2, 2];
            for (Int32 By = 0; By < 2; By += 1)
            {
                for (Int32 Bx = 0; Bx < 2; Bx += 1)
                {
                    Existing[By, Bx] = 10.0;
                    Target[By, Bx] = 10.0;
                    Valid[By, Bx] = true;
                }
            }

            return new Grid(
                1.0,
                2,
                2,
                500000.0,
                4000000.0,
                15,
                true,
                36.0,
                -90.0,
                Existing,
                Target,
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }

        /// <summary>
        /// The ten-acre sample in the main checkout. This branch does not carry that fixture.
        /// </summary>
        /// <returns>Full path of the sample AGD.</returns>
        private static String SampleField
            (
            )
        {
            return Path.Combine(MainCheckout(), "DotNET", "Fixtures", "FlowRibbon10Acre.agd");
        }

        /// <summary>
        /// Walks from this file's output up to the profiles repo, then to the main git checkout.
        /// </summary>
        /// <returns>Directory of the main checkout.</returns>
        private static String MainCheckout
            (
            )
        {
            DirectoryInfo? Dir = new DirectoryInfo(AppContext.BaseDirectory);
            while ((Dir != null) && !File.Exists(Path.Combine(Dir.FullName, "PROFILES_PLAN.md")))
            {
                Dir = Dir.Parent;
            }

            if (Dir == null)
            {
                throw new InvalidOperationException("The profiles repo was not found from the test output.");
            }

            String GitText = File.ReadAllText(Path.Combine(Dir.FullName, ".git")).Trim();
            const String Prefix = "gitdir:";
            if (!GitText.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The profiles .git file does not point at a git dir.");
            }

            DirectoryInfo GitDir = new DirectoryInfo(GitText.Substring(Prefix.Length).Trim());
            DirectoryInfo? Main = GitDir.Parent?.Parent?.Parent;
            if (Main == null)
            {
                throw new InvalidOperationException("The main checkout was not found.");
            }

            return Main.FullName;
        }
    }
}

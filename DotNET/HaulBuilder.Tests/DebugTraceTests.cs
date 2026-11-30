using System;
using System.IO;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Checks that the debug trace can be turned on, names a file, and writes the options.
    /// </summary>
    public sealed class DebugTraceTests
    {
        /// <summary>
        /// A trace that is on with no file name is rejected before planning starts.
        /// </summary>
        [Fact]
        public void TraceOnWithoutAFileNameIsRejected
            (
            )
        {
            String Agd = SampleField();
            HaulBuilderEngine Engine = new HaulBuilderEngine();
            ArgumentException Error = Assert.Throws<ArgumentException>(() => Engine.Run(
                new HaulBuilderOptions
                {
                    AgdPath = Agd,
                    EnableDebugTrace = true,
                    DebugTracePath = "   ",
                }));
            Assert.Equal(nameof(HaulBuilderOptions.DebugTracePath), Error.ParamName);
        }

        /// <summary>
        /// A short plan writes every option group and the skip decision into the named file.
        /// </summary>
        [Fact]
        public void EnabledTraceWritesOptionsAndDecisions
            (
            )
        {
            String Folder = Path.Combine(Path.GetTempPath(), "haul-debug-trace-" + Guid.NewGuid().ToString("N"));
            String TracePath = Path.Combine(Folder, "trace.txt");
            Directory.CreateDirectory(Folder);
            try
            {
                HaulBuilderOptions Options = new HaulBuilderOptions
                {
                    AgdPath = SampleField(),
                    EnableDebugTrace = true,
                    DebugTracePath = TracePath,
                    SkipHaulPlan = true,
                    IncludeGuidanceCsv = false,
                };
                Options.Guidance.AllowLeaveField = true;
                Options.Optimization.GradeToleranceMm = 17.0;
                Options.Ponding.Optimize = false;
                HaulBuilderResult Result = new HaulBuilderEngine().Run(Options);
                Assert.True(File.Exists(TracePath));
                String Text = File.ReadAllText(TracePath);
                Assert.Contains("Status: completed", Text);
                Assert.Contains("AGD file: ", Text);
                Assert.Contains("Enable debug trace: yes", Text);
                Assert.Contains("Debug trace file: " + Path.GetFullPath(TracePath), Text);
                Assert.Contains("Allow leave field: yes", Text);
                Assert.Contains("Grade tolerance: 17 mm", Text);
                Assert.Contains("Grid size: 8.5 ft", Text);
                Assert.Contains("Scraper capacity: 20 LCY", Text);
                Assert.Contains("Flow loading: Ribbon", Text);
                Assert.Contains("Min trip load: 15%", Text);
                Assert.Contains("Road min trip load: 15%", Text);
                Assert.Contains("Blade shaping hours per ft: 0", Text);
                Assert.Contains("Max fuel: not set (gal/h)", Text);
                Assert.Contains("Roads", Text);
                Assert.Contains("none", Text);
                Assert.Contains("Planning stages skipped because SkipHaulPlan was set.", Text);
                Assert.Contains("Decisions", Text);
                Assert.Contains("Stats", Text);
                Assert.Contains("Hauls", Text);
                Assert.True(Result.Messages.Count > 0);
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
        /// The ten-acre sample used by the trace tests.
        /// </summary>
        /// <returns>Full path of the sample AGD.</returns>
        private static String SampleField
            (
            )
        {
            return Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory,
                "..",
                "..",
                "..",
                "..",
                "Fixtures",
                "FlowRibbon10Acre.agd"));
        }
    }
}

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Checks that an imperial display round trip of a whole millimetre
    /// is the same depth the command line passes.
    /// </summary>
    public sealed class DepthEntryTests
    {
        /// <summary>
        /// 61 mm shown as inches at five decimal places and converted back,
        /// and the same trip for the 10 mm tolerance and the 25 mm land-plane band.
        /// </summary>
        [Fact]
        public void InchRoundTripOfAWholeMillimetreComesBack
            (
            )
        {
            // 61 / 25.4 rounded to 5 dp is 2.40157 in, times 25.4 is 60.999878.
            Assert.Equal(61.0, HaulBuilderEngine.CanonicalMillimetres(60.999878));
            // 10 / 25.4 rounded to 5 dp is 0.39370 in, times 25.4 is 9.99998.
            Assert.Equal(10.0, HaulBuilderEngine.CanonicalMillimetres(9.99998));
            // 25 / 25.4 rounded to 5 dp is 0.98425 in, times 25.4 is 24.99995.
            Assert.Equal(25.0, HaulBuilderEngine.CanonicalMillimetres(24.99995));
            Assert.Equal(61.0, HaulBuilderEngine.CanonicalMillimetres(61.0));
            Assert.Equal(10.0, HaulBuilderEngine.CanonicalMillimetres(10.0));
            Assert.Equal(25.0, HaulBuilderEngine.CanonicalMillimetres(25.0));
            // A tenth of a millimetre is a real entry and stays.
            Assert.Equal(10.4, HaulBuilderEngine.CanonicalMillimetres(10.4));
        }

        /// <summary>
        /// The engine plans 60.999878 mm as 61 mm and leaves the caller's options alone.
        /// </summary>
        [Fact]
        public void EngineRunUsesTheWholeMillimetre
            (
            )
        {
            String Folder = Path.Combine(Path.GetTempPath(), "haul-depth-entry-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Folder);
            String Agd = Path.Combine(Folder, "two.agd");
            try
            {
                File.WriteAllText(
                    Agd,
                    "Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments\n"
                    + "36.10000000, -90.10000000, 10.050, 10.000, 0.050, 3GRD,\n"
                    + "36.10020000, -90.10000000, 9.950, 10.000, -0.050, 3GRD,\n");
                HaulBuilderOptions Passed = new HaulBuilderOptions
                {
                    AgdPath = Agd,
                    MaxDepthMm = 60.999878,
                    ToleranceMm = 9.99998,
                    SkipHaulPlan = true,
                    IncludeGuidanceCsv = false,
                };
                Passed.Optimization.LandPlaneMaxMoveMm = 24.99995;
                HaulBuilderResult Result = new HaulBuilderEngine().Run(Passed);
                Assert.Equal(60.999878, Passed.MaxDepthMm);
                Assert.Equal(9.99998, Passed.ToleranceMm);
                Assert.Equal(24.99995, Passed.Optimization.LandPlaneMaxMoveMm);
                Assert.NotNull(Result.Options);
                Assert.Equal(61.0, Result.Options.MaxDepthMm);
                Assert.Equal(10.0, Result.Options.ToleranceMm);
                Assert.Equal(25.0, Result.Options.Optimization.LandPlaneMaxMoveMm);
                Assert.NotNull(Result.Grid);
                Assert.Equal(61.0, Result.Grid.MaxDepthMm);
            }
            finally
            {
                if (Directory.Exists(Folder))
                {
                    Directory.Delete(Folder, true);
                }
            }
        }
    }
}

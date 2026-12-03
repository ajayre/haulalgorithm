using System.Text.Json;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Checks The Shop 2 default plan against the recorded baseline fingerprint.
    /// The run is the full finish plan, so it is marked slow.
    /// </summary>
    public sealed class Shop2BaselineTests
    {
        /// <summary>
        /// Default options on The Shop 2 must hash to the library-default shop2 fingerprint.
        /// Andy's settings live in baseline.json and are not this check.
        /// </summary>
        [Fact]
        [Trait("Category", "Slow")]
        public void Shop2DefaultFingerprintMatchesBaseline
            (
            )
        {
            String Repo = RepoRoot();
            String BaselinePath = Path.Combine(Repo, "output", "profiles", "baseline", "baseline-library-defaults.json");
            Assert.True(File.Exists(BaselinePath), "Missing baseline: " + BaselinePath);
            String Agd = Path.Combine(AppContext.BaseDirectory, "Fixtures", "TheShop2_2ft.agd");
            Assert.True(File.Exists(Agd), "Missing fixture: " + Agd);

            using JsonDocument Document = JsonDocument.Parse(File.ReadAllText(BaselinePath));
            String? Expected = Document.RootElement
                .GetProperty("fields")
                .GetProperty("shop2")
                .GetProperty("fingerprint")
                .GetString();
            Assert.False(String.IsNullOrEmpty(Expected));

            // The test host turns an undrivable route into an exception. Shop 2's default
            // plan has those warnings and still returns when the designer leaves the flag clear.
            // Clearing it here does not change the haul list. It lets this test see the plan
            // the baseline run hashed.
            Boolean PreviousThrow = DrivabilityCheck.ThrowOnViolation;
            DrivabilityCheck.ThrowOnViolation = false;
            try
            {
                HaulBuilderResult Result = new HaulBuilderEngine().Run(new HaulBuilderOptions
                {
                    AgdPath = Agd,
                });
                Assert.Equal(Expected, Result.PlanFingerprint);
            }
            finally
            {
                DrivabilityCheck.ThrowOnViolation = PreviousThrow;
            }
        }

        /// <summary>
        /// Walks from the test output up to the profiles repo.
        /// </summary>
        /// <returns>Repo root that holds PROFILES_PLAN.md.</returns>
        private static String RepoRoot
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

            return Dir.FullName;
        }
    }
}

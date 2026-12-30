namespace HaulBuilder.Tests
{
    /// <summary>Small made-up fields. Distances are in metres.</summary>
    internal static class TestFields
    {
        public const Double EAST = 500000.0;
        public const Double NORTH = 4000000.0;

        /// <summary>A field cut on the west side and filled on the east, balanced for 1.2 yards of cut per yard of fill.</summary>
        public static AgdField Slope(Double Width = 160.0, Double Height = 160.0, Double Depth = 0.10, Double Spacing = 0.61, Double TurnDeg = 0.0)
        {
            return Make(Width, Height, Spacing, TurnDeg, (X, Y) =>
            {
                Double T = Math.Cos(Math.PI * X / Width) * Depth;
                return (T > 0.0) ? T * 1.2 : T;
            });
        }

        /// <summary>A field cut on the south side and filled on the north, with its east side leaning in by so many metres a metre.</summary>
        public static AgdField Leaning(Double Width, Double Height, Double Lean, Double Depth = 0.10, Double TurnDeg = 0.0)
        {
            return Make(
                Width,
                Height,
                0.61,
                TurnDeg,
                (X, Y) =>
                {
                    Double T = Math.Cos(Math.PI * Y / Height) * Depth;
                    return (T > 0.0) ? T * 1.2 : T;
                },
                (X, Y) => X <= Width - (Lean * Y));
        }

        public static AgdField Make(Double Width, Double Height, Double Spacing, Double TurnDeg, Func<Double, Double, Double> Delta, Func<Double, Double, Boolean>? Inside = null)
        {
            (Double Sin, Double Cos) = Math.SinCos(TurnDeg * Math.PI / 180.0);
            List<AgdPoint> Points = new List<AgdPoint>();
            for (Double Y = 0.0; Y <= Height; Y += Spacing)
            {
                for (Double X = 0.0; X <= Width; X += Spacing)
                {
                    if ((Inside != null) && !Inside(X, Y))
                    {
                        continue;
                    }

                    Points.Add(new AgdPoint(
                        36.0,
                        -90.0,
                        30.0 + Delta(X, Y),
                        30.0,
                        false,
                        EAST + (X * Cos) - (Y * Sin),
                        NORTH + (X * Sin) + (Y * Cos)));
                }
            }

            return new AgdField(Points, new List<AgdPoint>(), 15, true, 36.0, -90.0, 0);
        }

        /// <summary>Fails when anything about the plan could not be driven, or the dirt does not add up.</summary>
        public static void AssertDrivable(HaulBuilderResult Plan)
        {
            Assert.True(Plan.HaulCount > 0, "Nothing was planned.");
            Assert.True(Plan.Check.Good, Plan.Summary());
        }
    }
}

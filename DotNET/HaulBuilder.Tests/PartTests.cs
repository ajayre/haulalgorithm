namespace HaulBuilder.Tests
{
    /// <summary>The two pieces of mathematics everything rests on, and the checker itself.</summary>
    public sealed class PartTests
    {
        [Fact]
        public void Every_drive_ends_exactly_where_it_should()
        {
            Random Random = new Random(7);
            Drive[] Found = new Drive[Dubins.SHAPES];
            for (Int32 Trial = 0; Trial < 2000; Trial += 1)
            {
                Pose From = new Pose(Random.NextDouble() * 60.0, Random.NextDouble() * 60.0, Random.NextDouble() * 7.0);
                Pose To = new Pose(Random.NextDouble() * 60.0, Random.NextDouble() * 60.0, Random.NextDouble() * 7.0);
                Int32 Count = Dubins.Between(From, To, 6.858, Found);
                Assert.True(Count > 0);
                for (Int32 K = 0; K < Count; K += 1)
                {
                    Pose At = From;
                    foreach ((Int32 Move, Double Length) in Dubins.Moves(Found[K]))
                    {
                        At = Dubins.Advance(At, Move, Length, 6.858);
                    }

                    Assert.True(Geometry.Distance(At.X, At.Y, To.X, To.Y) < 1e-4);
                    Assert.True(Math.Cos(At.Heading - To.Heading) > 1.0 - 1e-6);
                }
            }
        }

        [Fact]
        public void Dirt_is_matched_for_the_least_carrying()
        {
            // Along a line, the least carrying is to match both sides in order.
            Random Random = new Random(3);
            for (Int32 Trial = 0; Trial < 20; Trial += 1)
            {
                List<(Double X, Double Y, Double Mass)> From = Enumerable.Range(0, 12).Select(_ => (Random.NextDouble() * 100.0, 0.0, 1.0)).ToList();
                List<(Double X, Double Y, Double Mass)> To = Enumerable.Range(0, 12).Select(_ => (Random.NextDouble() * 100.0, 0.0, 1.0)).ToList();
                Double Best = From.Select(P => P.X).OrderBy(X => X).Zip(To.Select(P => P.X).OrderBy(X => X), (A, B) => Math.Abs(A - B)).Average();
                (Double[] U, Double[] V, Double Mean) = DirtGuide.Match(From, To);
                Assert.Equal(Best, Mean, 6);
                for (Int32 I = 0; I < 12; I += 1)
                {
                    for (Int32 J = 0; J < 12; J += 1)
                    {
                        Assert.True(U[I] + V[J] <= Math.Abs(From[I].X - To[J].X) + 1e-6);
                    }
                }
            }
        }

        [Fact]
        public void The_checker_catches_a_broken_route()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            AgdField Field = TestFields.Slope(80.0, 80.0);
            Machine Machine = new Machine(Options);
            Ground Ground = Ground.FromField(Field);
            Clearance Room = new Clearance(Ground, Machine, 0.0, Options.KeepOut, Array.Empty<(Double X, Double Y, Double Radius)>());
            RoutePoint Point(Double X, Double Y)
            {
                return new RoutePoint(1, RoutePhase.Return, TestFields.EAST + X, TestFields.NORTH + Y, 0.0, false, 0);
            }

            // Jumps ten metres.
            List<RoutePoint> Jump = Enumerable.Range(0, 20).Select(I => Point(10.0 + (I * 0.5) + ((I > 10) ? 10.0 : 0.0), 40.0)).ToList();
            Assert.Equal(1, RouteCheck.Drive(Jump, Array.Empty<RouteRun>(), Ground, Machine, Room).Breaks);

            // Turns on a three metre radius.
            List<RoutePoint> Tight = Enumerable.Range(0, 30).Select(I => Point(40.0 + (3.0 * Math.Cos(I * 0.15)), 40.0 + (3.0 * Math.Sin(I * 0.15)))).ToList();
            Assert.True(RouteCheck.Drive(Tight, Array.Empty<RouteRun>(), Ground, Machine, Room).TightTurns > 0);

            // Drives off the field.
            List<RoutePoint> Off = Enumerable.Range(0, 40).Select(I => Point(70.0 + (I * 0.5), 40.0)).ToList();
            Assert.True(RouteCheck.Drive(Off, Array.Empty<RouteRun>(), Ground, Machine, Room).NoRoom > 0);
        }
    }

    /// <summary>The real field. Takes a few minutes.</summary>
    public sealed class Shop2Tests
    {
        [Fact]
        [Trait("Speed", "Slow")]
        public void Shop_2_is_finished_without_leaving_the_field()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions { AgdPath = Path.Combine(AppContext.BaseDirectory, "TheShop2_2ft.agd") };
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options);
            TestFields.AssertDrivable(Plan);
            Assert.True(Plan.LeftPerAcre <= 20.0, Plan.Summary());
            Assert.True(Plan.DieselCost < 7800.0, Plan.Summary());
            Assert.True(Plan.Loads.Average() > 0.93 * Plan.BowlBcy, Plan.Summary());
        }
    }
}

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
        public void Matching_from_a_guess_comes_to_the_same_worths()
        {
            Random Random = new Random(11);
            for (Int32 Trial = 0; Trial < 20; Trial += 1)
            {
                List<(Double X, Double Y, Double Mass)> Places(Int32 Count)
                {
                    return Enumerable.Range(0, Count).Select(_ => (Random.NextDouble() * 300.0, Random.NextDouble() * 300.0, 0.1 + Random.NextDouble())).ToList();
                }

                List<(Double X, Double Y, Double Mass)> From = Places(37);
                List<(Double X, Double Y, Double Mass)> To = Places(43);
                (Double[] U, Double[] V, Double Mean) = DirtGuide.Match(From, To);

                // Worths of the right shape at the wrong level, and worths that are no use at all.
                foreach (Double[] Hint in new[] { V.Select(W => W - 500.0).ToArray(), V.Select(_ => Random.NextDouble() * 400.0).ToArray() })
                {
                    (Double[] GuessU, Double[] GuessV, Double GuessMean) = DirtGuide.Match(From, To, null, null, Hint);
                    Assert.Equal(Mean, GuessMean, 6);
                    Assert.All(Enumerable.Range(0, U.Length), I => Assert.Equal(U[I], GuessU[I], 6));
                    Assert.All(Enumerable.Range(0, V.Length), J => Assert.Equal(V[J], GuessV[J], 6));
                }
            }
        }

        [Fact]
        public void Only_an_edge_that_slants_across_the_lanes_gets_lanes_of_its_own()
        {
            Machine Machine = new Machine(new HaulBuilderOptions());
            (List<LaneGuide> Edges, Int32 Added) Rule(AgdField Field)
            {
                Ground Ground = Ground.FromField(Field);
                Clearance Room = new Clearance(Ground, Machine, 0.0, new List<List<(Double X, Double Y)>>(), Array.Empty<(Double X, Double Y, Double Radius)>());
                List<LaneGuide> Edges = FieldEdges.Find(Room, Ground, Machine);
                FieldLanes Lanes = new FieldLanes(Ground, Machine, Room, Edges, Array.Empty<LaneGuide>());
                Int32 Sets = Enumerable.Range(0, Lanes.LaneCount).Count(L => (L == 0) || !Lanes.SameSet(L, L - 1));
                return (Edges, Sets - 2);
            }

            (List<LaneGuide> Square, Int32 ToSquare) = Rule(TestFields.Slope());
            Assert.Equal(4, Square.Count);
            Assert.Equal(0, ToSquare);

            (List<LaneGuide> Leaning, Int32 ToLeaning) = Rule(TestFields.Leaning(180.0, 150.0, 0.6));
            Assert.Equal(4, Leaning.Count);
            Assert.Equal(1, ToLeaning);
            LaneGuide Slant = Leaning.Single(E => Math.Abs(Math.Sin(2.0 * E.Heading)) > 0.1);
            Assert.Equal(0.0, Math.Sin(Slant.Heading - Math.Atan2(150.0, -90.0)), 0.01);

            // The outside lane runs right beside the edge.
            Double Outside = Slant.Lanes * Machine.Blade * 0.5;
            Double Edge = (180.0 - Slant.X - (0.6 * Slant.Y)) / Math.Sqrt(1.36);
            Assert.InRange(Edge - Outside, -0.6, 0.6);
        }

        /// <summary>
        /// Every trip looked best with two dumps that the machine could not grade back over one after the other, so every
        /// trip was dropped and hauling stopped with full loads still to be had. Lanes along the slanting edge would hide it.
        /// </summary>
        [Fact]
        public void A_pair_of_dumps_that_cannot_be_graded_does_not_stop_the_hauling()
        {
            Machine Machine = new Machine(new HaulBuilderOptions());
            Ground Ground = Ground.FromField(TestFields.Leaning(160.0, 150.0, 0.6));
            Clearance Room = new Clearance(Ground, Machine, 0.0, new List<List<(Double X, Double Y)>>(), Array.Empty<(Double X, Double Y, Double Radius)>());
            FieldLanes Lanes = new FieldLanes(Ground, Machine, Room, Array.Empty<LaneGuide>(), Array.Empty<LaneGuide>());
            HaulPlanner Planner = new HaulPlanner(Ground, Machine, Room, Lanes, 0.0, 0.25 * Machine.Bowl, Array.Empty<List<(Double X, Double Y)>>());
            List<Haul> Hauls = Planner.Plan(null, 0.0, 1.0, CancellationToken.None);
            Double Last = Hauls[^1].Cuts.Sum(C => C.Yards);
            Assert.True(Last < 0.5 * Machine.Bowl, $"Stopped after {Hauls.Count} hauls, the last of {Last:F1} yd.");
        }

        [Fact]
        public void The_step_limit_keeps_up_with_the_ground()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions { MaxStepMm = 150.0 };
            Machine Machine = new Machine(Options);
            Ground Ground = Ground.FromField(TestFields.Slope(100.0, 100.0, 0.5));
            Clearance Room = new Clearance(Ground, Machine, 0.0, Options.KeepOut, Array.Empty<(Double X, Double Y, Double Radius)>());
            FieldLanes Lanes = new FieldLanes(Ground, Machine, Room, Array.Empty<LaneGuide>(), Array.Empty<LaneGuide>());
            Lanes.Measure(new DirtGuide(Ground));
            StepLimit Steps = new StepLimit(Ground, Machine, Lanes);
            Steps.Look();
            Int32 Stations = Lanes.First(Lanes.LaneCount);
            Boolean[] Stopped()
            {
                return Enumerable.Range(0, 2 * Stations).Select(K => Steps.TooFar(K / 2, (K % 2) == 0)).ToArray();
            }

            Boolean[] Before = Stopped();
            Int32 Differences = 0;
            Random Random = new Random(5);
            for (Int32 Trial = 0; Trial < 60; Trial += 1)
            {
                Array.Clear(Lanes.Stale);
                Int32 Lane = Random.Next(Lanes.LaneCount);
                Int32 From = Random.Next(Lanes.Stations(Lane) / 2);
                Lanes.Drive(Lane, From, From + 60, (Trial % 2) == 0, 1000.0);
                Steps.Look();
                Boolean[] After = Stopped();

                // Every lane where the limit now says something else has to be looked at again.
                for (Int32 L = 0; L < Lanes.LaneCount; L += 1)
                {
                    for (Int32 K = 2 * Lanes.First(L); K < 2 * Lanes.First(L + 1); K += 1)
                    {
                        Differences += (Before[K] != After[K]) ? 1 : 0;
                        Assert.True((Before[K] == After[K]) || Lanes.Stale[L]);
                    }
                }

                // Measuring the whole field again has to say the same.
                Ground.AllTouched = true;
                Steps.Look();
                Assert.Equal(Stopped(), After);
                Before = After;
            }

            Assert.True(Differences > 0);
        }

        [Fact]
        public void A_hollow_is_worth_filling_until_water_can_run_out_of_it()
        {
            Ground Ground = Ground.FromField(TestFields.Make(100.0, 100.0, 0.61, 0.0, (X, Y) => (Geometry.Distance(X, Y, 50.0, 50.0) < 20.0) ? -0.3 : 0.0));
            Hollows Hollows = new Hollows(Ground, Array.Empty<List<(Double X, Double Y)>>());
            Int32 At(Double X, Double Y)
            {
                return Enumerable.Range(0, Ground.Count).MinBy(I => Geometry.Distance(Ground.X[I], Ground.Y[I], X, Y));
            }

            Hollows.Look();
            (Double Cut, Double Fill) = Hollows.Worth(At(50.0, 50.0));
            Assert.True((Fill > 0.0) && (Cut < 0.0));
            Assert.Equal((0.0, 0.0), Hollows.Worth(At(5.0, 5.0)));

            // There is a way out over the high ground, and it leads to the field edge.
            Int32[] WayOut = Enumerable.Range(0, Ground.Count).Where(I => Hollows.Worth(I).Cut > 0.0).ToArray();
            Assert.Contains(WayOut, I => Math.Min(Math.Min(Ground.X[I], Ground.Y[I]), Math.Min(100.0 - Ground.X[I], 100.0 - Ground.Y[I])) < 2.0);

            // A ditch to the edge lets the water out.
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                if ((Ground.X[I] > 50.0) && (Math.Abs(Ground.Y[I] - 50.0) < 3.0))
                {
                    Ground.Delta[I] = -0.35;
                }
            }

            Hollows.Look();
            Assert.All(Enumerable.Range(0, Ground.Count), I => Assert.Equal((0.0, 0.0), Hollows.Worth(I)));
        }

        [Fact]
        public void Water_only_leaves_the_field_at_its_exits()
        {
            // The field falls to the west.
            Ground Ground = Ground.FromField(TestFields.Make(100.0, 100.0, 0.61, 0.0, (X, Y) => X * 0.005));
            Int32 At(Double X, Double Y)
            {
                return Enumerable.Range(0, Ground.Count).MinBy(I => Geometry.Distance(Ground.X[I], Ground.Y[I], X, Y));
            }

            Double WorthInTheWest(params List<(Double X, Double Y)>[] Exits)
            {
                Hollows Hollows = new Hollows(Ground, Exits);
                Hollows.Look();
                return Hollows.Worth(At(3.0, 50.0)).Fill;
            }

            (Double X, Double Y) Place(Double X, Double Y)
            {
                return (X + Ground.OriginX, Y + Ground.OriginY);
            }

            Assert.Equal(0.0, WorthInTheWest());
            Assert.Equal(0.0, WorthInTheWest(new List<(Double X, Double Y)> { Place(-2.0, 0.0), Place(-2.0, 100.0) }));
            Assert.Equal(0.0, WorthInTheWest(new List<(Double X, Double Y)> { Place(-2.0, 50.0) }));
            Assert.True(WorthInTheWest(new List<(Double X, Double Y)> { Place(102.0, 50.0) }) > 0.0);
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

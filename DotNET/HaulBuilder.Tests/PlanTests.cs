namespace HaulBuilder.Tests
{
    /// <summary>Whole plans on small fields.</summary>
    public sealed class PlanTests
    {
        [Theory]
        [InlineData(0.0)]
        [InlineData(20.0)]
        [InlineData(45.0)]
        [InlineData(71.0)]
        public void A_field_at_any_angle_is_finished_without_leaving_it(Double TurnDeg)
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope(TurnDeg: TurnDeg));
            TestFields.AssertDrivable(Plan);
            Assert.True(Plan.LeftPerAcre <= 25.0, Plan.Summary());
            foreach (RoutePoint P in Plan.Route)
            {
                (Double X, Double Y) = Unturn(P, TurnDeg);
                Assert.InRange(X, -1.0, 161.0);
                Assert.InRange(Y, -1.0, 161.0);
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(20.0)]
        public void The_ground_beside_a_slanting_edge_is_reached(Double TurnDeg)
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Leaning(180.0, 150.0, 1.0, 0.25, TurnDeg));
            TestFields.AssertDrivable(Plan);

            // Without lanes along the edge it is 18%. What is left is in the sharp corners.
            Assert.True(Plan.CutOutOfReachBcy < 0.14 * Plan.CutBcy, Plan.Summary());
        }

        [Fact]
        public void The_machine_goes_no_further_out_than_allowed()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions { LeaveFieldFt = 33.0 };
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            TestFields.AssertDrivable(Plan);
            Double Out = 33.0 * 0.3048;
            Assert.All(Plan.Route, P => Assert.InRange(P.X - TestFields.EAST, -Out - 1.0, 160.0 + Out + 1.0));
            Assert.Contains(Plan.Route, P => (P.X - TestFields.EAST < -1.0) || (P.X - TestFields.EAST > 161.0));
        }

        [Fact]
        public void Hauling_ends_at_the_stop_point()
        {
            HaulBuilderResult Early = new HaulBuilderEngine().Run(new HaulBuilderOptions { StopBcyPerAcre = 60.0 }, TestFields.Slope());
            HaulBuilderResult Late = new HaulBuilderEngine().Run(new HaulBuilderOptions { StopBcyPerAcre = 20.0 }, TestFields.Slope());

            // One more load would have gone past it.
            Assert.InRange(Early.LeftPerAcre, 60.0 - (2.0 * Early.BowlBcy / Early.Acres), 60.0);
            Assert.True(Early.HaulCount < Late.HaulCount);
        }

        [Fact]
        public void Loads_are_full_and_none_is_under_the_smallest_allowed()
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions { SmallestLoadPct = 30.0 }, TestFields.Slope());
            Assert.All(Plan.Loads, Load => Assert.InRange(Load, (0.30 * Plan.BowlBcy) - 1e-6, Plan.BowlBcy + 1e-6));
            Assert.True(Plan.Loads.Average() > 0.85 * Plan.BowlBcy, Plan.Summary());
        }

        [Theory]
        [InlineData(80.0, 80.0, 0.0)]
        [InlineData(80.0, 80.0, 150.0)]
        [InlineData(60.0, 95.0, 0.0)]
        public void The_machine_keeps_clear_of_the_pivot_and_the_arm_hardly_moves(Double X, Double Y, Double ArmLengthFt)
        {
            HaulBuilderOptions Options = new HaulBuilderOptions
            {
                Pivot = new CenterPivot(TestFields.EAST + X, TestFields.NORTH + Y) { ArmLengthFt = ArmLengthFt },
            };
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            TestFields.AssertDrivable(Plan);
            Assert.InRange(Plan.PivotStops.Count, 1, 3);
            Assert.Equal(1, Plan.PivotStops[0].FirstHaul);
            Assert.Equal(0.0, Plan.PivotStops[0].TurnDeg);
            Assert.Equal(Plan.HaulCount, Plan.PivotStops[^1].LastHaul);
            for (Int32 I = 1; I < Plan.PivotStops.Count; I += 1)
            {
                Assert.Equal(Plan.PivotStops[I - 1].LastHaul + 1, Plan.PivotStops[I].FirstHaul);
                Double Off = (Plan.PivotStops[I - 1].BearingDeg + Plan.PivotStops[I].TurnDeg - Plan.PivotStops[I].BearingDeg) / 360.0;
                Assert.Equal(Math.Round(Off), Off, 6);
            }

            // Measured here from the route alone: half the arm, the clearance and half the machine.
            Double Keep = (7.0 + 25.0 + 7.0) * 0.3048;
            Double KeepFromPoint = (10.0 + 7.0) * 0.3048;
            Double Nearest = Double.MaxValue;
            Double NearestPoint = Double.MaxValue;
            foreach (RoutePoint P in Plan.Route)
            {
                Double Dx = P.X - TestFields.EAST - X;
                Double Dy = P.Y - TestFields.NORTH - Y;
                Double Bearing = Plan.PivotStops.First(S => P.Haul <= S.LastHaul).BearingDeg * Math.PI / 180.0;
                NearestPoint = Math.Min(NearestPoint, Math.Sqrt((Dx * Dx) + (Dy * Dy)));
                Double Along = (Dx * Math.Sin(Bearing)) + (Dy * Math.Cos(Bearing));
                if (Along < 0.0)
                {
                    continue;
                }

                Along = Math.Min(Along, Plan.PivotArmM);
                Dx -= Along * Math.Sin(Bearing);
                Dy -= Along * Math.Cos(Bearing);
                Nearest = Math.Min(Nearest, Math.Sqrt((Dx * Dx) + (Dy * Dy)));
            }

            Assert.InRange(Nearest, Keep - 0.75, Double.MaxValue);
            Assert.InRange(NearestPoint, KeepFromPoint - 0.75, Double.MaxValue);
            Assert.True((ArmLengthFt > 0.0) ? Math.Abs(Plan.PivotArmM - (150.0 * 0.3048)) < 0.01 : Plan.PivotArmM is > 50.0 and < 80.0, Plan.PivotArmM.ToString());
        }

        [Fact]
        public void A_pad_is_built_round_a_pivot_that_stands_on_it()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions
            {
                Pivot = new CenterPivot(TestFields.EAST + 80.0, TestFields.NORTH + 76.0),
            };
            Options.WellPads.Add(new WellPad(TestFields.EAST + 80.0, TestFields.NORTH + 80.0));
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            TestFields.AssertDrivable(Plan);
            Assert.InRange(Plan.PivotStops.Count, 1, 3);
            Assert.True(Plan.RoadsAndPads[0].FinishedShare > 0.4, Plan.Summary());
        }

        [Fact]
        public void A_deep_cut_comes_down_evenly()
        {
            AgdField Deep = TestFields.Slope(Depth: 0.6);
            HaulBuilderResult Free = new HaulBuilderEngine().Run(new HaulBuilderOptions { MaxStepMm = 0.0 }, Deep);
            HaulBuilderResult Level = new HaulBuilderEngine().Run(new HaulBuilderOptions { MaxStepMm = 200.0 }, Deep);
            TestFields.AssertDrivable(Free);
            TestFields.AssertDrivable(Level);
            Assert.True(Free.Check.DeepestTrenchM > 0.25, Free.Summary());
            Assert.True(Level.Check.DeepestTrenchM <= 0.2, Level.Summary());
            Assert.True(Level.LeftPerAcre <= Free.LeftPerAcre + 5.0, Level.Summary());
        }

        [Fact]
        public void Without_a_pivot_there_is_nothing_to_move()
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope());
            Assert.Empty(Plan.PivotStops);
            Assert.Equal(0.0, Plan.PivotArmM);
        }

        [Fact]
        public void No_load_needs_more_than_two_cuts_and_two_dumps()
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope());
            foreach (IGrouping<Int32, RouteRun> Haul in Plan.Runs.GroupBy(R => R.Haul))
            {
                Assert.InRange(Haul.Count(R => R.Phase == RoutePhase.Cut), 1, 2);
                Assert.InRange(Haul.Count(R => R.Phase == RoutePhase.Fill), 1, 2);
                Assert.Equal(Haul.Count(R => R.Phase == RoutePhase.Fill), Haul.Count(R => R.Phase == RoutePhase.Grade));
            }
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(17.0)]
        [InlineData(33.0)]
        [InlineData(45.0)]
        [InlineData(78.0)]
        public void A_road_and_pad_are_built_at_any_angle(Double RoadDeg)
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            (Double Sin, Double Cos) = Math.SinCos(RoadDeg * Math.PI / 180.0);
            Double X = TestFields.EAST + 80.0;
            Double Y = TestFields.NORTH + 80.0;
            Options.Roads.Add(new RoadCentreline(new[] { (X, Y), (X + (50.0 * Cos), Y + (50.0 * Sin)) }));
            Options.WellPads.Add(new WellPad(X, Y));
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            TestFields.AssertDrivable(Plan);
            RaisedSurface Road = Plan.RoadsAndPads[0];
            RaisedSurface Pad = Plan.RoadsAndPads[1];
            Assert.True(Road.FillLeftBcy < 0.12 * Road.FillBcy, Plan.Summary());
            Assert.True(Pad.FillLeftBcy < 0.08 * Pad.FillBcy, Plan.Summary());
            Assert.True(Pad.FinishedShare > 0.75, Plan.Summary());

            // Nothing drives over the well.
            Double Clear = (10.0 + 7.0) * 0.3048;
            Assert.All(Plan.Route, P => Assert.True(Math.Sqrt(((P.X - X) * (P.X - X)) + ((P.Y - Y) * (P.Y - Y))) > Clear - 1.0));
        }

        [Fact]
        public void A_road_round_a_curve_is_built_right_across_with_no_slots()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            (Double X, Double Y)[] Curve =
            {
                (25.0, 70.0), (60.0, 70.0), (68.0, 71.4), (75.0, 75.5), (80.2, 81.7), (83.0, 89.3), (83.0, 135.0),
            };
            Options.Roads.Add(new RoadCentreline(Curve.Select(P => (TestFields.EAST + P.X, TestFields.NORTH + P.Y)).ToList()));
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            TestFields.AssertDrivable(Plan);
            Assert.True(MissingAcross(Plan, Curve) < 0.10, Plan.Summary());
        }

        /// <summary>The most that is missing, on average, from any line straight across a road. A slot shows up as a line that was never filled.</summary>
        private static Double MissingAcross(HaulBuilderResult Plan, (Double X, Double Y)[] Road)
        {
            Double Most = 0.0;
            for (Int32 V = 1; V < Road.Length; V += 1)
            {
                Double Dx = Road[V].X - Road[V - 1].X;
                Double Dy = Road[V].Y - Road[V - 1].Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                foreach (IGrouping<Int32, Double> Line in Plan.Surface
                    .Where(P => P.Surface == 1)
                    .Select(P => (Along: (((P.X - TestFields.EAST - Road[V - 1].X) * Dx) + ((P.Y - TestFields.NORTH - Road[V - 1].Y) * Dy)) / Length,
                        Across: (((P.Y - TestFields.NORTH - Road[V - 1].Y) * Dx) - ((P.X - TestFields.EAST - Road[V - 1].X) * Dy)) / Length,
                        P.EndM))
                    .Where(P => (P.Along >= 0.0) && (P.Along <= Length) && (Math.Abs(P.Across) < 2.0))
                    .GroupBy(P => (Int32)(P.Along / 0.7), P => P.EndM))
                {
                    Most = (Line.Count() >= 4) ? Math.Max(Most, -Line.Average()) : Most;
                }
            }

            return Most;
        }

        [Fact]
        public void The_checker_finds_the_road_that_cannot_be_built()
        {
            RoadChecker Checker = new RoadChecker(new HaulBuilderOptions(), TestFields.Slope());
            RoadCentreline Road(params (Double X, Double Y)[] At)
            {
                return new RoadCentreline(At.Select(P => (TestFields.EAST + P.X, TestFields.NORTH + P.Y)).ToList());
            }

            Assert.All(Checker.Check(Road((40.0, 80.0), (120.0, 80.0))), S => Assert.True(S.CanBuild));

            // Along the edge there is room beside it, but none to run out at the far end.
            List<RoadStretch> Edge = Checker.Check(Road((40.0, 4.0), (159.0, 4.0)));
            Assert.Equal(2, Edge.Count);
            Assert.True(Edge[0].CanBuild);
            Assert.False(Edge[1].CanBuild);
            Assert.InRange(Edge[1].FromM, 90.0, 110.0);

            // The outer blade would hang over the edge.
            Assert.All(Checker.Check(Road((40.0, 1.0), (100.0, 1.0))), S => Assert.False(S.CanBuild));
        }

        [Fact]
        public void The_reach_map_agrees_with_the_checker()
        {
            const Int32 LANES = 2;
            RoadChecker Checker = new RoadChecker(new HaulBuilderOptions(), TestFields.Slope());
            RoadReachMap Map = Checker.Reach(LANES, 1.0);
            RoadReach At(Double X, Double Y)
            {
                Int32 Column = (Int32)(TestFields.EAST + X - Map.WestM);
                Int32 Row = (Int32)(TestFields.NORTH + Y - Map.SouthM);
                return Map.Cells[(Row * Map.Width) + Column];
            }

            Assert.Equal(RoadReach.AnyDirection, At(80.0, 80.0));
            Assert.Equal(RoadReach.SomeDirections, At(80.0, 5.0));
            Assert.Equal(RoadReach.Nowhere, At(80.0, 0.5));
            Assert.Equal(RoadReach.Nowhere, At(3.0, 3.0));

            // No road that can be built has its middle where the map says none can go.
            for (Double Turn = 0.0; Turn < Math.PI; Turn += Math.PI / 12.0)
            {
                for (Double Off = 1.5; Off < 80.0; Off += 6.0)
                {
                    (Double Sin, Double Cos) = Math.SinCos(Turn);
                    RoadCentreline Road = new RoadCentreline(new[]
                    {
                        (TestFields.EAST + Off - (3.0 * Cos), TestFields.NORTH + Off - (3.0 * Sin)),
                        (TestFields.EAST + Off + (3.0 * Cos), TestFields.NORTH + Off + (3.0 * Sin)),
                    });
                    if (Checker.LanesAcross(Road) == LANES && Checker.Check(Road).All(S => S.CanBuild))
                    {
                        Assert.NotEqual(RoadReach.Nowhere, At(Off, Off));
                    }
                }
            }
        }

        [Fact]
        public void A_road_keeps_its_name_in_the_report()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Roads.Add(new RoadCentreline(new[] { (TestFields.EAST + 40.0, TestFields.NORTH + 80.0), (TestFields.EAST + 120.0, TestFields.NORTH + 80.0) }) { Name = "South levee" });
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            Assert.Equal("South levee", Plan.RoadsAndPads[0].Name);
        }

        [Fact]
        public void A_pad_on_high_ground_is_cut_down()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.WellPads.Add(new WellPad(TestFields.EAST + 40.0, TestFields.NORTH + 80.0));
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope(Depth: 0.70));
            TestFields.AssertDrivable(Plan);
            SurfacePoint[] Pad = Plan.Surface.Where(P => P.Surface == 1).ToArray();
            Assert.True(Pad.Average(P => P.StartM) > 0.02, "The pad was meant to start high.");
            Assert.True(Pad.Count(P => P.EndM > 0.0101) < 0.15 * Pad.Length, Plan.Summary());
        }

        [Fact]
        public void Keep_out_areas_are_never_entered()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Double X = TestFields.EAST;
            Double Y = TestFields.NORTH;
            Options.KeepOut.Add(new List<(Double X, Double Y)> { (X + 70.0, Y + 60.0), (X + 95.0, Y + 70.0), (X + 80.0, Y + 100.0) });
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            TestFields.AssertDrivable(Plan);
            Double Nearest = Plan.Route.Min(P => Geometry.DistanceOutside(P.X, P.Y, Options.KeepOut[0]));
            Assert.True(Nearest > (7.0 * 0.3048) - 1.0, "Came within " + Nearest + " m.");
        }

        [Fact]
        public void Dirt_is_driven_round_a_keep_out_area_and_what_is_inside_is_left_alone()
        {
            // It stands across the middle, between all of the cut and all of the fill.
            AgdField Field = TestFields.Slope(Width: 250.0, Height: 250.0);
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.KeepOut.Add(Block(75.0, 105.0, 175.0, 145.0));
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, Field);
            TestFields.AssertDrivable(Plan);
            Assert.True(Plan.LeftPerAcre <= Options.StopBcyPerAcre + 0.1, Plan.Summary());
            Assert.Equal(100.0 * 40.0 / Constants.M2_PER_ACRE, Plan.Acres - Plan.WorkAcres, 0.03);
            SurfacePoint[] Inside = Plan.Surface.Where(P => Geometry.DistanceOutside(P.X, P.Y, Options.KeepOut[0]) < 0.0).ToArray();
            Assert.NotEmpty(Inside);
            Assert.All(Inside, P => Assert.Equal((0.0, 0.0), (P.StartM, P.EndM)));
            Assert.All(Plan.Route, P => Assert.True(Geometry.DistanceOutside(P.X, P.Y, Options.KeepOut[0]) > 1.7));
        }

        /// <summary>Areas of all shapes, standing where there is cut on one side of them and fill on the other.</summary>
        [Theory]
        [InlineData("slanted")]
        [InlineData("diamond")]
        [InlineData("notched")]
        [InlineData("round")]
        [InlineData("diamond, clockwise")]
        [InlineData("diamond, not surveyed")]
        public void The_ground_beside_a_keep_out_area_of_any_shape_is_reached(String Shape)
        {
            (Double X, Double Y)[] Corners = Shape.Split(',')[0] switch
            {
                "slanted" => new[] { (95.0, 125.0), (80.0, 110.0), (90.0, 98.0), (112.0, 97.0), (145.0, 122.0), (138.0, 141.0) },
                "notched" => new[] { (100.0, 80.0), (150.0, 130.0), (130.0, 150.0), (115.0, 135.0), (105.0, 145.0), (70.0, 110.0) },
                "round" => Enumerable.Range(0, 24).Select(I => (120.0 + (25.0 * Math.Cos(I * Math.PI / 12.0)), 120.0 + (25.0 * Math.Sin(I * Math.PI / 12.0)))).ToArray(),
                _ => new[] { (120.0, 90.0), (150.0, 120.0), (120.0, 150.0), (90.0, 120.0) },
            };
            List<(Double X, Double Y)> Area = Corners.Select(C => (TestFields.EAST + C.X, TestFields.NORTH + C.Y)).ToList();
            if (Shape.EndsWith("clockwise", StringComparison.Ordinal))
            {
                Area.Reverse();
            }

            AgdField Field = Shape.EndsWith("surveyed", StringComparison.Ordinal)
                ? TestFields.Make(240.0, 240.0, 0.61, 0.0, Dig, (X, Y) => Geometry.DistanceOutside(X, Y, Corners.ToList()) > 0.0)
                : TestFields.Make(240.0, 240.0, 0.61, 0.0, Dig);
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.KeepOut.Add(Area);
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, Field);
            TestFields.AssertDrivable(Plan);
            Assert.All(Plan.Route, P => Assert.True(Geometry.DistanceOutside(P.X, P.Y, Area) > (7.0 * 0.3048) - 0.5));

            // The blade cannot get right up to the area, because half the machine is wider than half the blade.
            Boolean[] Reach = new HaulBuilderEngine().FindReach(Options, Plan.Surface.Select(P => (P.X, P.Y)).ToList());
            Int32[] Beside = Enumerable.Range(0, Reach.Length)
                .Where(I => Geometry.DistanceOutside(Plan.Surface[I].X, Plan.Surface[I].Y, Area) is > 2.0 and < 15.0)
                .ToArray();
            Double Missed = Beside.Count(I => !Reach[I]) / (Double)Beside.Length;

            // Without lanes along its sides it is 20% to 55%. What is left is mostly inside the notch, where there is no way out.
            Assert.True(Missed < 0.06, $"{Missed:P1} of the ground beside it is out of reach.");

            static Double Dig(Double X, Double Y)
            {
                Double T = Math.Cos(Math.PI * X / 240.0) * 0.10;
                return (T > 0.0) ? T * 1.2 : T;
            }
        }

        [Fact]
        public void Dirt_in_a_keep_out_area_is_not_counted_on_to_build_a_road()
        {
            HaulBuilderResult Build(Double Mound, Boolean KeepOut)
            {
                HaulBuilderOptions Options = new HaulBuilderOptions();
                Options.Roads.Add(new RoadCentreline(new[] { (TestFields.EAST + 5.0, TestFields.NORTH + 20.0), (TestFields.EAST + 150.0, TestFields.NORTH + 20.0) }));
                if (KeepOut)
                {
                    Options.KeepOut.Add(Block(60.0, 80.0, 100.0, 120.0));
                }

                return new HaulBuilderEngine().Run(Options, TestFields.Make(160.0, 160.0, 0.61, 0.0, (X, Y) => ((X > 62.0) && (X < 98.0) && (Y > 82.0) && (Y < 118.0)) ? Mound : 0.0));
            }

            // A tall mound inside makes no difference to how far the field is lowered for the road.
            HaulBuilderResult Flat = Build(0.0, true);
            HaulBuilderResult Tall = Build(1.0, true);
            Assert.Equal(Flat.FieldLoweredM, Tall.FieldLoweredM, 9);
            Assert.True(Build(1.0, false).FieldLoweredM < Tall.FieldLoweredM);
            TestFields.AssertDrivable(Tall);
        }

        /// <summary>A third of the dirt is missing. What is left of the fill is one even layer, not finished ground beside holes.</summary>
        [Fact]
        public void A_field_short_of_dirt_is_left_evenly_low()
        {
            AgdField Field = TestFields.Make(160.0, 160.0, 0.61, 0.0, (X, Y) => (Math.Cos(Math.PI * X / 160.0) * 0.30) - ((X > 80.0) ? 0.10 : 0.0));
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), Field);
            TestFields.AssertDrivable(Plan);
            Assert.True(Plan.SurplusBcy < 0.0, Plan.Summary());
            Assert.InRange(Plan.LeftLowM, 0.03, 0.30);
            SurfacePoint[] Deep = Plan.Surface.Where(P => (P.StartM < -Plan.LeftLowM - 0.05) && (P.Y > TestFields.NORTH + 20.0) && (P.Y < TestFields.NORTH + 140.0) && (P.X < TestFields.EAST + 140.0)).ToArray();
            Assert.True(Deep.Length > 1000);
            Assert.True(Deep.Count(P => Math.Abs(P.EndM + Plan.LeftLowM) < 0.03) > 0.9 * Deep.Length, Plan.Summary());
            Assert.All(Plan.Surface, P => Assert.True((P.StartM >= 0.0) || (P.EndM < 0.02 - P.LeftLowM)));
        }

        [Fact]
        public void A_balanced_field_is_not_left_low()
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope());
            Assert.Equal(0.0, Plan.LeftLowM);
            Assert.All(Plan.Surface, P => Assert.Equal(0.0, P.LeftLowM));
        }

        /// <summary>The reach found beforehand is what the plan itself reports, with a road, a pad and a keep-out area in the way.</summary>
        [Fact]
        public void Reach_can_be_found_before_there_is_a_design()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.Roads.Add(new RoadCentreline(new[] { (TestFields.EAST + 5.0, TestFields.NORTH + 20.0), (TestFields.EAST + 150.0, TestFields.NORTH + 20.0) }));
            Options.KeepOut.Add(Block(60.0, 80.0, 100.0, 120.0));
            AgdField Field = TestFields.Slope();
            Boolean[] Reach = new HaulBuilderEngine().FindReach(Options, Field.Points.Select(P => (P.Easting, P.Northing)).ToList());
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(Options, Field);
            Assert.Contains(true, Reach);
            Double Out = Enumerable.Range(0, Reach.Length)
                .Where(I => !Reach[I] && (Plan.Surface[I].StartM > 0.010))
                .Sum(I => Plan.Surface[I].StartM) * 0.61 * 0.61 * 1.30795062;
            Assert.True(Out > 1.0);
            Assert.Equal(Plan.CutOutOfReachBcy, Out, 1);
        }

        private static List<(Double X, Double Y)> Block(Double West, Double South, Double East, Double North)
        {
            return new List<(Double X, Double Y)>
            {
                (TestFields.EAST + West, TestFields.NORTH + South),
                (TestFields.EAST + East, TestFields.NORTH + South),
                (TestFields.EAST + East, TestFields.NORTH + North),
                (TestFields.EAST + West, TestFields.NORTH + North),
            };
        }

        [Fact]
        public void The_same_field_always_gives_the_same_plan()
        {
            HaulBuilderResult First = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope());
            HaulBuilderResult Second = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope());
            Assert.Equal(First.Route, Second.Route);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void A_debug_trace_tells_the_story_and_changes_nothing(Boolean Everything)
        {
            HaulBuilderOptions Make(String Trace)
            {
                HaulBuilderOptions Options = new HaulBuilderOptions { DebugTracePath = Trace };
                if (Everything)
                {
                    Options.Pivot = new CenterPivot(TestFields.EAST + 60.0, TestFields.NORTH + 95.0);
                    Options.Roads.Add(new RoadCentreline(new[] { (TestFields.EAST + 5.0, TestFields.NORTH + 20.0), (TestFields.EAST + 150.0, TestFields.NORTH + 20.0) }));
                }

                return Options;
            }

            String Folder = Path.Combine(Path.GetTempPath(), "haul-trace-" + Guid.NewGuid().ToString("N"));
            String File = Path.Combine(Folder, "new", "trace.txt");
            try
            {
                HaulBuilderResult Quiet = new HaulBuilderEngine().Run(Make(String.Empty), TestFields.Slope());
                HaulBuilderResult Told = new HaulBuilderEngine().Run(Make(File), TestFields.Slope());
                Assert.Equal(Quiet.Route, Told.Route);
                Assert.Equal(Quiet.Runs, Told.Runs);
                String Text = System.IO.File.ReadAllText(File);
                Assert.Contains("ToleranceMm: 10", Text);
                Assert.Contains("Stopped: " + Told.StopReason, Text);
                Assert.Contains("Status: completed", Text);
                String[] Driven = Text[Text.IndexOf("==== Hauls as driven", StringComparison.Ordinal)..].Split('\n');
                Assert.Equal(Told.HaulCount, Driven.Count(L => Int32.TryParse(L.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(), out _)));
                Assert.Equal(Everything, Text.Contains("Arm parked at"));
            }
            finally
            {
                Directory.Delete(Folder, true);
            }
        }

        [Fact]
        public void Progress_only_goes_up_says_what_is_done_and_changes_nothing()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions { Pivot = new CenterPivot(TestFields.EAST + 60.0, TestFields.NORTH + 95.0) };
            Options.Roads.Add(new RoadCentreline(new[] { (TestFields.EAST + 5.0, TestFields.NORTH + 20.0), (TestFields.EAST + 150.0, TestFields.NORTH + 20.0) }));
            Heard Heard = new Heard();
            HaulBuilderResult Told = new HaulBuilderEngine().Run(Options, TestFields.Slope(), Heard);
            HaulBuilderResult Quiet = new HaulBuilderEngine().Run(Options, TestFields.Slope());
            Assert.Equal(Quiet.Route, Told.Route);
            Assert.Equal(Heard.All.Select(P => P.Share).Order(), Heard.All.Select(P => P.Share));
            Assert.All(Heard.All, P => Assert.InRange(P.Share, 0.0, 1.0));
            foreach (String Start in new[] { "Matching cuts", "Haul 2: ", "Trying pivot arm position 1 of ", "Finishing roads and pads, haul ", "Checking the route" })
            {
                Assert.Contains(Heard.All, P => P.Doing.StartsWith(Start, StringComparison.Ordinal));
            }
        }

        /// <summary>Keeps every report. Unlike <see cref="Progress{T}"/> it keeps them in order.</summary>
        private sealed class Heard : IProgress<HaulProgress>
        {
            public List<HaulProgress> All { get; } = new List<HaulProgress>();

            public void Report(HaulProgress Value)
            {
                All.Add(Value);
            }
        }

        [Fact]
        public void A_run_that_fails_or_is_stopped_still_leaves_its_trace()
        {
            String File = Path.Combine(Path.GetTempPath(), "haul-trace-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                HaulBuilderOptions Bad = new HaulBuilderOptions { DebugTracePath = File, BladeWidthMm = 0.0 };
                Assert.Throws<ArgumentOutOfRangeException>(() => new HaulBuilderEngine().Run(Bad, TestFields.Slope()));
                Assert.Contains("Status: failed", System.IO.File.ReadAllText(File));

                HaulBuilderOptions Good = new HaulBuilderOptions { DebugTracePath = File };
                Assert.Throws<OperationCanceledException>(() => new HaulBuilderEngine().Run(Good, TestFields.Slope(), null, new CancellationToken(true)));
                Assert.Contains("Status: canceled", System.IO.File.ReadAllText(File));
            }
            finally
            {
                System.IO.File.Delete(File);
            }
        }

        [Fact]
        public void A_coarse_survey_still_works()
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope(Spacing: 3.0));
            TestFields.AssertDrivable(Plan);
            Assert.True(Plan.LeftPerAcre <= 25.0, Plan.Summary());
        }

        [Fact]
        public void A_field_already_at_grade_needs_no_hauls()
        {
            HaulBuilderResult Plan = new HaulBuilderEngine().Run(new HaulBuilderOptions(), TestFields.Slope(Depth: 0.004));
            Assert.Equal(0, Plan.HaulCount);
            Assert.True(Plan.Check.Good);
        }

        [Fact]
        public void A_bad_machine_is_refused()
        {
            HaulBuilderOptions Options = new HaulBuilderOptions { BladeWidthMm = 0.0 };
            Assert.Throws<ArgumentOutOfRangeException>(() => new HaulBuilderEngine().Run(Options, TestFields.Slope()));
        }

        private static (Double X, Double Y) Unturn(RoutePoint P, Double TurnDeg)
        {
            (Double Sin, Double Cos) = Math.SinCos(TurnDeg * Math.PI / 180.0);
            Double Dx = P.X - TestFields.EAST;
            Double Dy = P.Y - TestFields.NORTH;
            return ((Dx * Cos) + (Dy * Sin), (Dy * Cos) - (Dx * Sin));
        }
    }
}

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

namespace HaulBuilder
{
    /// <summary>Plans the hauls that turn a surveyed field into its design.</summary>
    public sealed class HaulBuilderEngine
    {
        /// <summary>Share of the run done when the planning of hauls starts, and when it ends.</summary>
        private const Double PLANNING_FROM = 0.05;
        private const Double PLANNING_TO = 0.96;

        /// <summary>
        /// Makes a plan.
        /// </summary>
        /// <param name="Options">The job, the machine and the fuel.</param>
        /// <param name="Progress">Told how far the run has got and what it is doing.</param>
        /// <param name="Cancel">Stops the run.</param>
        /// <returns>The plan. It has been driven over the original survey and measured.</returns>
        public HaulBuilderResult Run(HaulBuilderOptions Options, IProgress<HaulProgress>? Progress = null, CancellationToken Cancel = default)
        {
            return Traced(
                Options,
                Trace =>
                {
                    Progress?.Report(new HaulProgress(0.0, "Reading the survey and design"));
                    Trace?.Input(Options.AgdPath);
                    return Agd.Parse(Options.AgdPath);
                },
                Progress,
                Cancel);
        }

        /// <summary>
        /// Makes a plan for a field that has already been read.
        /// </summary>
        /// <param name="Options">The job, the machine and the fuel.</param>
        /// <param name="Field">The survey and design.</param>
        /// <param name="Progress">Told how far the run has got and what it is doing.</param>
        /// <param name="Cancel">Stops the run.</param>
        /// <returns>The plan. It has been driven over the original survey and measured.</returns>
        public HaulBuilderResult Run(HaulBuilderOptions Options, AgdField Field, IProgress<HaulProgress>? Progress = null, CancellationToken Cancel = default)
        {
            return Traced(Options, _ => Field, Progress, Cancel);
        }

        /// <summary>
        /// Finds which places the machine can work: it can be driven onto before them and off after them, with room to turn.
        /// Dirt anywhere else stays where it is, so a design should not count on it. Heights make no difference.
        /// The pivot arm is not counted, because it can be moved.
        /// </summary>
        /// <param name="Options">The machine, the field limit, the roads and pads, and the keep-out areas.</param>
        /// <param name="Places">Places all over the field, in project metres.</param>
        /// <returns>True for each place the machine can work.</returns>
        public Boolean[] FindReach(HaulBuilderOptions Options, IReadOnlyList<(Double X, Double Y)> Places)
        {
            Options.Validate();
            Machine Machine = new Machine(Options);
            Ground Ground = Ground.FromPlaces(Places);
            Ground.KeepOut(Options.KeepOut);
            RoadPads Raised = RoadPads.Apply(Ground, Options, Machine);
            Clearance Room = new Clearance(Ground, Machine, Options.LeaveFieldFt * Constants.FEET_TO_METERS, Options.KeepOut, Raised.Wells);
            if (Options.Pivot != null)
            {
                Double ToEdge = Room.ToEdge(Options.Pivot.X - Ground.OriginX, Options.Pivot.Y - Ground.OriginY);
                if (ToEdge > 0.0)
                {
                    PivotArm Arm = new PivotArm(Options.Pivot, Ground, Machine, ToEdge);
                    Room = new Clearance(Ground, Machine, Options.LeaveFieldFt * Constants.FEET_TO_METERS, Options.KeepOut, Raised.Wells.Append((Arm.X, Arm.Y, Arm.KeepFromPoint)));
                }
            }

            Boolean[] Reachable = new FieldLanes(Ground, Machine, Room, FieldEdges.Find(Room, Ground, Machine), Raised.Guides).Reachable;
            if (Ground.Count == Places.Count)
            {
                return Reachable;
            }

            // Places far apart are filled in between, and each takes the answer of the ground nearest to it.
            PointIndex Index = new PointIndex(Ground.X, Ground.Y, 5.0);
            return Places.Select(P => Reachable[Index.Nearest(P.X - Ground.OriginX, P.Y - Ground.OriginY).Point]).ToArray();
        }

        /// <summary>Makes the plan, with a debug trace when one is asked for. A run that fails is traced as well.</summary>
        private static HaulBuilderResult Traced(HaulBuilderOptions Options, Func<DebugTrace?, AgdField> Read, IProgress<HaulProgress>? Progress, CancellationToken Cancel)
        {
            if (String.IsNullOrWhiteSpace(Options.DebugTracePath))
            {
                return Plan(Options, Read(null), null, Progress, Cancel);
            }

            using DebugTrace Trace = new DebugTrace(Options.DebugTracePath);
            try
            {
                Trace.Begin(Options);
                Trace.Heading("Field");
                return Plan(Options, Read(Trace), Trace, Progress, Cancel);
            }
            catch (Exception Problem)
            {
                Trace.Fail(Problem);
                throw;
            }
        }

        private static HaulBuilderResult Plan(HaulBuilderOptions Options, AgdField Field, DebugTrace? Trace, IProgress<HaulProgress>? Progress, CancellationToken Cancel)
        {
            void Tell(Double Share, String Doing)
            {
                Progress?.Report(new HaulProgress(Share, Doing));
            }

            Options.Validate();
            Tell(0.01, "Laying out the ground");
            Machine Machine = new Machine(Options);
            Trace?.Say($"Survey read: {Field.Points.Count} points, {Field.Boundary.Count} on the boundary, {Field.Skipped} skipped");
            Ground Ground = Ground.FromField(Field);
            Trace?.Say($"Ground: {Ground.Count} points {Ground.Spacing:F3} m apart, {Ground.Acres:F2} acres, origin {Ground.OriginX:F2}, {Ground.OriginY:F2}");
            Ground.KeepOut(Options.KeepOut);
            if (Options.KeepOut.Count > 0)
            {
                Trace?.Say($"Keep-out areas: {Options.KeepOut.Count}, covering {Ground.Acres - Ground.WorkAcres:F2} acres of the field");
            }

            Trace?.Say($"Field exits for water: {Options.FieldExits.Count}. Without any, every edge drains");
            if ((Options.Roads.Count > 0) || (Options.WellPads.Count > 0))
            {
                Tell(0.01, "Laying out the roads and well pads");
            }

            RoadPads Raised = RoadPads.Apply(Ground, Options, Machine);
            foreach (RaisedSurface Built in Raised.Surfaces)
            {
                Trace?.Say($"{Built.Name} is surface {Built.Surface}: {Built.FillBcy:F0} yd, {Built.BuildHeightM * 1000.0:F0} mm high, {Built.WidthM:F1} m wide, {Built.HandFillBcy:F1} yd by hand");
            }

            Tell(0.02, "Mapping where the machine has room to drive");
            Clearance Room = new Clearance(Ground, Machine, Options.LeaveFieldFt * Constants.FEET_TO_METERS, Options.KeepOut, Raised.Wells);
            PivotArm? Arm = null;
            if (Options.Pivot != null)
            {
                Double ToEdge = Room.ToEdge(Options.Pivot.X - Ground.OriginX, Options.Pivot.Y - Ground.OriginY);
                if (ToEdge <= 0.0)
                {
                    throw new InvalidOperationException("The pivot point is outside the field.");
                }

                Arm = new PivotArm(Options.Pivot, Ground, Machine, ToEdge);

                // The machine may never drive over the pivot point, wherever the arm is.
                Room = new Clearance(Ground, Machine, Options.LeaveFieldFt * Constants.FEET_TO_METERS, Options.KeepOut, Raised.Wells.Append((Arm.X, Arm.Y, Arm.KeepFromPoint)));
                Trace?.Say($"Pivot arm {Arm.Length:F1} m long, machine keeps {Arm.KeepAway:F1} m from it and {Arm.KeepFromPoint:F1} m from the pivot point");
            }

            Tell(0.03, "Ruling lanes across the field");
            FieldLanes Lanes = new FieldLanes(Ground, Machine, Room, FieldEdges.Find(Room, Ground, Machine), Raised.Guides);
            Raised.BalanceReachable(Ground, Machine, Lanes.Reachable);
            Double Cut = Ground.CutLeft(Machine.Tolerance);
            Double Supply = Ground.CutLeft(0.0, Lanes.Reachable);
            Double Surplus = Supply - Ground.FillLeft(0.0, Machine.Shrink, Lanes.Reachable);
            Double StopYards = Options.StopBcyPerAcre * Ground.WorkAcres;
            Trace?.Say($"Field lowered {Raised.FieldLoweredM * 1000.0:F1} mm to supply roads and pads");
            Trace?.Say($"To cut {Cut:F0} yd, to fill {Ground.FillLeft(Machine.Tolerance, Machine.Shrink):F0} yd, surplus in reach {Surplus:F0} yd");

            // Less than the tolerance is no shortage worth planning for. Every plan that ends at the stop point is that short.
            Double LeftLow = (Surplus < 0.0) ? Ground.LeaveLow(Supply, Machine.Shrink, Lanes.Reachable) : 0.0;
            if (LeftLow > Machine.Tolerance)
            {
                // The dirt left at the stop point does not come either.
                Ground.MeasureFromDesign();
                LeftLow = Ground.LeaveLow(Math.Max(0.0, Supply - StopYards), Machine.Shrink, Lanes.Reachable);
                Trace?.Say($"Short of dirt, so the fills are left {LeftLow * 1000.0:F0} mm low");
            }
            else
            {
                Ground.MeasureFromDesign();
                LeftLow = 0.0;
            }

            Double[] Start = (Double[])Ground.Delta.Clone();
            Double[] Low = (Double[])Ground.LeftLow.Clone();
            if (Trace != null)
            {
                Trace.Say($"Lanes: {Lanes.LaneCount}. Points in reach: {Lanes.Reachable.Count(R => R)} of {Ground.Count}, with {Ground.CutLeft(Machine.Tolerance, Lanes.Reachable):F0} yd to cut");
                Lanes.Describe(Trace);
                Trace.Machine(Machine);
                Trace.Heading("Planning");
            }

            HaulPlanner Planner = new HaulPlanner(Ground, Machine, Room, Lanes, StopYards, Options.SmallestLoadPct / 100.0 * Machine.Bowl, Options.FieldExits, Arm, Trace);
            List<Haul> Hauls = Planner.Plan(Progress, PLANNING_FROM, PLANNING_TO, Cancel);
            Tell(PLANNING_TO, $"Writing the route for {Hauls.Count:N0} hauls");
            (List<RoutePoint> Route, List<RouteRun> Runs) = new RouteWriter(Lanes, Machine, Ground).Write(Hauls);
            Trace?.Heading("Route check");
            Trace?.Say($"Route written: {Hauls.Count} hauls, {Runs.Count} runs, {Route.Count} points");

            Tell(0.97, $"Checking the route: driving all {Hauls.Count:N0} hauls over the survey");

            // Start again from the survey and drive the route for real. Everything reported comes from this.
            Array.Copy(Start, Ground.Delta, Start.Length);
            Room.Unpark();
            RouteReport Check = RouteCheck.Drive(Route, Runs, Ground, Machine, Room, Arm, Planner.Stops, Trace);
            Trace?.Say($"Route driven over the survey");
            Ground.MeasureFromDesign();
            foreach (RaisedSurface Built in Raised.Surfaces)
            {
                Built.FillLeftBcy = RoadPads.Missing(Ground, Machine, Built.Surface, Machine.Tolerance);
                Built.FinishedShare = Share(Ground, Machine.Tolerance, Built.Surface);
            }

            HaulBuilderResult Result = new HaulBuilderResult
            {
                Options = Options,
                Field = Field,
                Route = Route,
                Runs = Runs,
                Surface = Enumerable.Range(0, Ground.Count)
                    .Select(I => new SurfacePoint(Ground.X[I] + Ground.OriginX, Ground.Y[I] + Ground.OriginY, Start[I] - Low[I], Ground.Delta[I], Ground.Surface[I], Low[I]))
                    .ToArray(),
                RoadsAndPads = Raised.Surfaces,
                Check = Check,
                HaulCount = Hauls.Count,
                Loads = Hauls.Select(H => H.Yards).ToArray(),
                BowlBcy = Machine.Bowl,
                Acres = Ground.Acres,
                WorkAcres = Ground.WorkAcres,
                CutBcy = Cut,
                CutLeftBcy = Ground.CutLeft(Machine.Tolerance),
                CutOutOfReachBcy = Ground.CutLeft(Machine.Tolerance) - Ground.CutLeft(Machine.Tolerance, Lanes.Reachable),
                FillLeftBcy = Ground.FillLeft(Machine.Tolerance, Machine.Shrink),
                SurplusBcy = Surplus,
                LeftLowM = LeftLow,
                FieldLoweredM = Raised.FieldLoweredM,
                StopReason = Planner.StopReason,
                PivotStops = Planner.Stops,
                PivotArmM = Arm?.Length ?? 0.0,
                FinishedShare = Share(Ground, Machine.Tolerance, null),
            };
            Trace?.Finish(Result, Machine);
            return Result;
        }

        private static Double Share(Ground Ground, Double Tolerance, Int32? Surface)
        {
            Int32 All = 0;
            Int32 Done = 0;
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                if ((Surface == null) || (Ground.Surface[I] == Surface))
                {
                    All += 1;
                    Done += (Math.Abs(Ground.Delta[I]) <= Tolerance + 1e-9) ? 1 : 0;
                }
            }

            return Done / (Double)Math.Max(1, All);
        }
    }
}

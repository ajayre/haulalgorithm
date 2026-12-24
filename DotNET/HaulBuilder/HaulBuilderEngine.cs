namespace HaulBuilder
{
    /// <summary>Plans the hauls that turn a surveyed field into its design.</summary>
    public sealed class HaulBuilderEngine
    {
        /// <summary>
        /// Makes a plan.
        /// </summary>
        /// <param name="Options">The job, the machine and the fuel.</param>
        /// <param name="Progress">Told the share of the cut that has been planned, from 0 to 1.</param>
        /// <param name="Cancel">Stops the run.</param>
        /// <returns>The plan. It has been driven over the original survey and measured.</returns>
        public HaulBuilderResult Run(HaulBuilderOptions Options, IProgress<Double>? Progress = null, CancellationToken Cancel = default)
        {
            return Run(Options, Agd.Parse(Options.AgdPath), Progress, Cancel);
        }

        /// <summary>
        /// Makes a plan for a field that has already been read.
        /// </summary>
        /// <param name="Options">The job, the machine and the fuel.</param>
        /// <param name="Field">The survey and design.</param>
        /// <param name="Progress">Told the share of the cut that has been planned, from 0 to 1.</param>
        /// <param name="Cancel">Stops the run.</param>
        /// <returns>The plan. It has been driven over the original survey and measured.</returns>
        public HaulBuilderResult Run(HaulBuilderOptions Options, AgdField Field, IProgress<Double>? Progress = null, CancellationToken Cancel = default)
        {
            Options.Validate();
            Machine Machine = new Machine(Options);
            Ground Ground = Ground.FromField(Field);
            RoadPads Raised = RoadPads.Apply(Ground, Options, Machine);
            Double[] Start = (Double[])Ground.Delta.Clone();
            Double Cut = Ground.CutLeft(Machine.Tolerance);
            Double Surplus = Ground.CutLeft(0.0) - Ground.FillLeft(0.0, Machine.Shrink);

            Clearance Room = new Clearance(Ground, Machine, Options.LeaveFieldFt * Constants.FEET_TO_METERS, Options.KeepOut, Raised.Wells);
            FieldLanes Lanes = new FieldLanes(Ground, Machine, Room, Raised.Guides);
            HaulPlanner Planner = new HaulPlanner(Ground, Machine, Room, Lanes, Options.StopBcyPerAcre * Ground.Acres, Options.SmallestLoadPct / 100.0 * Machine.Bowl);
            List<Haul> Hauls = Planner.Plan(Progress, Cancel);
            (List<RoutePoint> Route, List<RouteRun> Runs) = new RouteWriter(Lanes, Machine, Ground).Write(Hauls);

            // Start again from the survey and drive the route for real. Everything reported comes from this.
            Array.Copy(Start, Ground.Delta, Start.Length);
            RouteReport Check = RouteCheck.Drive(Route, Runs, Ground, Machine, Room);
            foreach (RaisedSurface Built in Raised.Surfaces)
            {
                Built.FillLeftBcy = RoadPads.Missing(Ground, Machine, Built.Surface, Machine.Tolerance);
                Built.FinishedShare = Share(Ground, Machine.Tolerance, Built.Surface);
            }

            return new HaulBuilderResult
            {
                Options = Options,
                Field = Field,
                Route = Route,
                Runs = Runs,
                Surface = Enumerable.Range(0, Ground.Count)
                    .Select(I => new SurfacePoint(Ground.X[I] + Ground.OriginX, Ground.Y[I] + Ground.OriginY, Start[I], Ground.Delta[I], Ground.Surface[I]))
                    .ToArray(),
                RoadsAndPads = Raised.Surfaces,
                Check = Check,
                HaulCount = Hauls.Count,
                Loads = Hauls.Select(H => H.Yards).ToArray(),
                BowlBcy = Machine.Bowl,
                Acres = Ground.Acres,
                CutBcy = Cut,
                CutLeftBcy = Ground.CutLeft(Machine.Tolerance),
                CutOutOfReachBcy = Ground.CutLeft(Machine.Tolerance) - Ground.CutLeft(Machine.Tolerance, Lanes.Reachable),
                FillLeftBcy = Ground.FillLeft(Machine.Tolerance, Machine.Shrink),
                SurplusBcy = Surplus,
                FieldLoweredM = Raised.FieldLoweredM,
                StopReason = Planner.StopReason,
                FinishedShare = Share(Ground, Machine.Tolerance, null),
            };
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

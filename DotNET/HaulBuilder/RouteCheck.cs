namespace HaulBuilder
{
    /// <summary>What an independent drive over the finished route found.</summary>
    public sealed class RouteReport
    {
        /// <summary>Gets places where the route jumps instead of driving. Any at all is a fault.</summary>
        public Int32 Breaks { get; internal set; }

        /// <summary>Gets places where the route turns tighter than the machine can. Any at all is a fault.</summary>
        public Int32 TightTurns { get; internal set; }

        /// <summary>Gets points where the machine has no room: past the field limit, at a well, or in a keep-out area. Any at all is a fault.</summary>
        public Int32 NoRoom { get; internal set; }

        /// <summary>Gets points closer to the pivot arm than allowed, where it was parked at the time. Any at all is a fault.</summary>
        public Int32 NearPivot { get; internal set; }

        /// <summary>Gets hauls whose cut and dump differ by more than a tenth of a yard. Any at all is a fault.</summary>
        public Int32 Unbalanced { get; internal set; }

        /// <summary>Gets the biggest difference between a run's planned yards and the yards the blade really found.</summary>
        public Double WorstRunErrorBcy { get; internal set; }

        /// <summary>Gets a value indicating whether the route has no faults.</summary>
        public Boolean Good
        {
            get { return (Breaks == 0) && (TightTurns == 0) && (NoRoom == 0) && (NearPivot == 0) && (Unbalanced == 0) && (WorstRunErrorBcy < RouteCheck.WORST_RUN_BCY); }
        }

        /// <summary>Gets metres driven in each phase.</summary>
        public Dictionary<RoutePhase, Double> DistanceM { get; } = new Dictionary<RoutePhase, Double>();

        /// <summary>Gets the deepest a cut left its lane below the ground on both sides of it, in metres.</summary>
        public Double DeepestTrenchM { get; internal set; }

        /// <summary>Gets the haul that left the deepest trench.</summary>
        public Int32 DeepestTrenchHaul { get; internal set; }

        /// <summary>Gets metres driven on full lock.</summary>
        public Double TurningM { get; internal set; }

        /// <summary>Gets hours driven.</summary>
        public Double Hours { get; internal set; }

        /// <summary>Gets gallons of diesel.</summary>
        public Double Gallons { get; internal set; }
    }

    /// <summary>
    /// Drives the finished route over the original survey, knowing nothing about how it was planned.
    /// It uses only the route points, so a mistake in the planner shows up here.
    /// </summary>
    internal static class RouteCheck
    {
        /// <summary>A curve sampled every half metre reads a little tight. This allows for it.</summary>
        private const Double RADIUS_SLACK = 0.97;

        /// <summary>The planner reads the room off a map with half-metre cells.</summary>
        private const Double MAP_SLACK_M = 0.75;

        /// <summary>A run this far from its planned yards is a fault.</summary>
        internal const Double WORST_RUN_BCY = 0.25;

        public static RouteReport Drive(
            IReadOnlyList<RoutePoint> Points,
            IReadOnlyList<RouteRun> Runs,
            Ground Ground,
            Machine Machine,
            Clearance Room,
            PivotArm? Arm = null,
            IReadOnlyList<PivotStop>? Stops = null,
            DebugTrace? Trace = null)
        {
            RouteReport Report = new RouteReport();
            foreach (RoutePhase Phase in Enum.GetValues<RoutePhase>())
            {
                Report.DistanceM[Phase] = 0.0;
            }

            Int32 Stop = 0;
            for (Int32 I = 0; I < Points.Count; I += 1)
            {
                RoutePoint To = Points[I];
                if ((Arm != null) && (Stops != null))
                {
                    while ((Stop < Stops.Count) && (To.Haul > Stops[Stop].LastHaul))
                    {
                        Stop += 1;
                    }

                    // A haul that no stop covers is a fault as well.
                    if ((Stop >= Stops.Count) || (Arm.Room(To.X - Ground.OriginX, To.Y - Ground.OriginY, Stops[Stop].BearingDeg) < -MAP_SLACK_M))
                    {
                        Report.NearPivot += 1;
                        Trace?.Fault("too near the pivot", To.Haul, To.X, To.Y, 0.0);
                    }
                }

                if (Room.At(To.X - Ground.OriginX, To.Y - Ground.OriginY) < -MAP_SLACK_M)
                {
                    Report.NoRoom += 1;
                    Trace?.Fault("no room, metres short", To.Haul, To.X, To.Y, -Room.At(To.X - Ground.OriginX, To.Y - Ground.OriginY));
                }

                if (I == 0)
                {
                    continue;
                }

                RoutePoint From = Points[I - 1];
                Double Length = Geometry.Distance(From.X, From.Y, To.X, To.Y);
                if (Length > 0.75)
                {
                    Report.Breaks += 1;
                    Trace?.Fault("break, metres jumped", To.Haul, To.X, To.Y, Length);
                }

                Gait Gait = GaitFor(Machine, To);
                Double Seconds = Length / Gait.Speed;
                Report.Hours += Seconds / Constants.SECONDS_PER_HOUR;
                Report.Gallons += Seconds * Gait.GallonsPerSecond;
                Report.DistanceM[To.Phase] += Length;
                Report.TurningM += To.Turning ? Length : 0.0;
            }

            Report.TightTurns = CountTight(Points, Machine.Radius * RADIUS_SLACK, Trace);
            MoveDirt(Points, Runs, Ground, Machine, Report, Trace);
            return Report;
        }

        /// <summary>How the machine drives the step that ends at a point.</summary>
        public static Gait GaitFor(Machine Machine, in RoutePoint To)
        {
            return To.Phase switch
            {
                RoutePhase.Cut => Machine.Cut,
                RoutePhase.Fill => Machine.Fill,
                RoutePhase.Grade => Machine.Grade,
                RoutePhase.Haul => To.Turning ? Machine.HaulTurn : Machine.Haul,
                _ => To.Turning ? Machine.ReturnTurn : Machine.Return,
            };
        }

        /// <summary>Measures the turn over every four metres of route from the positions alone.</summary>
        private static Int32 CountTight(IReadOnlyList<RoutePoint> Points, Double Radius, DebugTrace? Trace)
        {
            const Double REACH = 2.0;
            Int32 Tight = 0;
            Double[] Along = new Double[Points.Count];
            for (Int32 I = 1; I < Points.Count; I += 1)
            {
                Along[I] = Along[I - 1] + Geometry.Distance(Points[I - 1].X, Points[I - 1].Y, Points[I].X, Points[I].Y);
            }

            Int32 A = 0;
            Int32 C = 0;
            for (Int32 B = 0; B < Points.Count; B += 1)
            {
                while ((A < B) && (Along[B] - Along[A + 1] >= REACH))
                {
                    A += 1;
                }

                while ((C < Points.Count - 1) && (Along[C] - Along[B] < REACH))
                {
                    C += 1;
                }

                Double Ab = Geometry.Distance(Points[A].X, Points[A].Y, Points[B].X, Points[B].Y);
                Double Bc = Geometry.Distance(Points[B].X, Points[B].Y, Points[C].X, Points[C].Y);
                Double Ac = Geometry.Distance(Points[A].X, Points[A].Y, Points[C].X, Points[C].Y);
                if ((Ab < REACH * 0.9) || (Bc < REACH * 0.9))
                {
                    continue;
                }

                Double Twice = Math.Abs(((Points[B].X - Points[A].X) * (Points[C].Y - Points[A].Y))
                    - ((Points[B].Y - Points[A].Y) * (Points[C].X - Points[A].X)));
                if ((Twice > 1e-9) && ((Ab * Bc * Ac / (2.0 * Twice)) < Radius))
                {
                    Tight += 1;
                    Trace?.Fault("tight turn, metres radius", Points[B].Haul, Points[B].X, Points[B].Y, Ab * Bc * Ac / (2.0 * Twice));
                }
            }

            return Tight;
        }

        /// <summary>Cuts and fills the survey under each run and weighs what moved.</summary>
        private static void MoveDirt(
            IReadOnlyList<RoutePoint> Points,
            IReadOnlyList<RouteRun> Runs,
            Ground Ground,
            Machine Machine,
            RouteReport Report,
            DebugTrace? Trace)
        {
            PointIndex Index = new PointIndex(Ground.X, Ground.Y, 5.0);
            Int32 At = 0;
            Double Bowl = 0.0;
            Int32 Haul = 0;
            void Balance()
            {
                if (Math.Abs(Bowl) > 0.1)
                {
                    Report.Unbalanced += 1;
                    Trace?.Fault("unbalanced, yards left in the bowl", Haul, Points[At].X, Points[At].Y, Bowl);
                }
            }

            foreach (RouteRun Run in Runs)
            {
                while (Points[At].Run != Run.Run)
                {
                    At += 1;
                }

                RoutePoint First = Points[At - 1];
                while ((At + 1 < Points.Count) && (Points[At + 1].Run == Run.Run))
                {
                    At += 1;
                }

                RoutePoint Last = Points[At];
                if (Run.Phase == RoutePhase.Grade)
                {
                    continue;
                }

                if (Run.Haul != Haul)
                {
                    Balance();
                    Haul = Run.Haul;
                    Bowl = 0.0;
                }

                Boolean Cutting = Run.Phase == RoutePhase.Cut;
                Double Moved = Sweep(First, Last, Run, Cutting, Index, Ground, Machine);
                Report.WorstRunErrorBcy = Math.Max(Report.WorstRunErrorBcy, Math.Abs(Moved - Run.Bcy));
                if (Math.Abs(Moved - Run.Bcy) >= WORST_RUN_BCY)
                {
                    Trace?.Fault("run off its plan, yards", Run.Haul, First.X, First.Y, Moved - Run.Bcy);
                }

                Bowl += Cutting ? Moved : -Moved;
                Double Trench = Cutting ? TrenchLeft(First, Last, Run, Index, Ground) : 0.0;
                if (Trench > Report.DeepestTrenchM)
                {
                    Report.DeepestTrenchM = Trench;
                    Report.DeepestTrenchHaul = Run.Haul;
                }
            }

            Balance();
        }

        /// <summary>
        /// How far a cut lies below the ground on both sides of it. The lower side counts, because the machine can get out there.
        /// It is the middle value along the cut, so one hole beside it does not decide it.
        /// </summary>
        private static Double TrenchLeft(RoutePoint First, RoutePoint Last, RouteRun Run, PointIndex Index, Ground Ground)
        {
            Double Ax = First.X - Ground.OriginX;
            Double Ay = First.Y - Ground.OriginY;
            Double Length = Geometry.Distance(First.X, First.Y, Last.X, Last.Y);
            Double Ux = (Last.X - First.X) / Length;
            Double Uy = (Last.Y - First.Y) / Length;
            Int32 Count = (Int32)(Length / Run.WidthM);
            if (Count < 3)
            {
                return 0.0;
            }

            // Along the cut in squares of one blade width: the lane itself, and the same width on its left and right.
            Double[,] Sum = new Double[Count, 3];
            Int32[,] Points = new Int32[Count, 3];
            foreach (Int32 I in Index.Around(Ax + (Ux * Length * 0.5), Ay + (Uy * Length * 0.5), (Length * Constants.HALF_SCALE) + (2.0 * Run.WidthM)))
            {
                Double Dx = Ground.X[I] - Ax;
                Double Dy = Ground.Y[I] - Ay;
                Int32 Square = (Int32)Math.Floor(((Dx * Ux) + (Dy * Uy)) / Run.WidthM);
                Int32 Side = (Int32)Math.Floor((((Dy * Ux) - (Dx * Uy)) / Run.WidthM) + 1.5);
                if ((Square >= 0) && (Square < Count) && (Side >= 0) && (Side < 3))
                {
                    Sum[Square, Side] += Ground.AboveField(I);
                    Points[Square, Side] += 1;
                }
            }

            Double[] Depth = Enumerable.Range(0, Count)
                .Where(S => (Points[S, 0] > 0) && (Points[S, 1] > 0) && (Points[S, 2] > 0))
                .Select(S => Math.Min(Sum[S, 0] / Points[S, 0], Sum[S, 2] / Points[S, 2]) - (Sum[S, 1] / Points[S, 1]))
                .Order()
                .ToArray();
            return (Depth.Length < 3) ? 0.0 : Depth[Depth.Length / 2];
        }

        private static Double Sweep(RoutePoint First, RoutePoint Last, RouteRun Run, Boolean Cutting, PointIndex Index, Ground Ground, Machine Machine)
        {
            Double Ax = First.X - Ground.OriginX;
            Double Ay = First.Y - Ground.OriginY;
            Double Length = Geometry.Distance(First.X, First.Y, Last.X, Last.Y);
            Double Ux = (Last.X - First.X) / Length;
            Double Uy = (Last.Y - First.Y) / Length;
            Double Half = Run.WidthM * Constants.HALF_SCALE;
            Double Reach = (Length * Constants.HALF_SCALE) + Half + 1.0;
            List<(Double Along, Int32 Point)> Under = new List<(Double Along, Int32 Point)>();
            foreach (Int32 I in Index.Around(Ax + (Ux * Length * 0.5), Ay + (Uy * Length * 0.5), Reach))
            {
                Double Dx = Ground.X[I] - Ax;
                Double Dy = Ground.Y[I] - Ay;
                Double Along = (Dx * Ux) + (Dy * Uy);
                Double Across = (Dy * Ux) - (Dx * Uy);
                if ((Along >= 0.0) && (Along < Length) && (Math.Abs(Across) <= Half))
                {
                    Under.Add((Along, I));
                }
            }

            // The bowl fills, or empties, part way along the last stretch. The blade is eased up over all of it.
            Double Each = Ground.YardsPerMetre * (Cutting ? 1.0 : Machine.Shrink);
            Double Moved = 0.0;
            foreach (IGrouping<Int32, (Double Along, Int32 Point)> Stretch in Under.GroupBy(U => (Int32)(U.Along / FieldLanes.STATION)).OrderBy(G => G.Key))
            {
                List<(Int32 Point, Double Depth)> Bite = new List<(Int32 Point, Double Depth)>();
                // The blade follows the height of whichever surface most of it is over.
                Int32 Over = Stretch.GroupBy(U => Ground.Surface[U.Point]).OrderByDescending(G => G.Count()).ThenBy(G => (G.Key == Run.Surface) ? 0 : 1).ThenBy(G => G.Key).First().Key;
                foreach (Int32 I in Stretch.Select(U => U.Point).Where(I => Ground.Surface[I] == Over))
                {
                    Double Need = Cutting ? Ground.Delta[I] : -Ground.Delta[I];
                    if (Need > 0.0)
                    {
                        Bite.Add((I, Math.Min(Machine.Lift, Need)));
                    }
                }

                Double Yards = Bite.Sum(D => D.Depth) * Each;
                if (Yards <= 0.0)
                {
                    continue;
                }

                Double Share = Math.Min(1.0, (Run.Bcy - Moved) / Yards);
                foreach ((Int32 I, Double Depth) in Bite)
                {
                    Ground.Delta[I] += (Cutting ? -Depth : Depth) * Share;
                }

                Moved += Yards * Share;
                if (Share < 1.0)
                {
                    break;
                }
            }

            return Moved;
        }
    }
}

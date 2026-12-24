namespace HaulBuilder
{
    /// <summary>
    /// Chooses the hauls, one at a time.
    /// Every haul considered is a complete trip: drive to the cut, dig, carry, dump, turn, grade back over the
    /// dump. A trip the machine cannot drive is never considered, so no route has to be repaired afterwards.
    /// Of the trips that can be driven, the one that moves dirt for the least diesel is taken.
    /// </summary>
    internal sealed class HaulPlanner
    {
        /// <summary>Most separate runs in one cut or one dump.</summary>
        private const Int32 MOST_RUNS = 2;

        /// <summary>A bowl this full is driven away without looking for more.</summary>
        private const Double FULL = 0.97;

        /// <summary>Cuts looked at in full for each haul.</summary>
        private const Int32 CUTS_TRIED = 24;

        /// <summary>Longest the blade stays down over finished ground between two pieces of work.</summary>
        private const Double LONGEST_GAP_M = 12.0;

        /// <summary>Distance between places a run may start along unbroken work.</summary>
        private const Double START_EVERY_M = 36.0;

        /// <summary>Furthest the machine goes between two cuts for the same load.</summary>
        private const Double SECOND_CUT_REACH_M = 150.0;

        /// <summary>
        /// Starting the next cut a metre further from the last one is charged as this many metres of empty driving.
        /// It keeps the operator working one area at a time, for about two percent more diesel.
        /// </summary>
        private const Double WANDER = 2.0;

        /// <summary>Beyond this the next cut is somewhere else, however far.</summary>
        private const Double ELSEWHERE_M = 200.0;

        /// <summary>A yard is worth moving while it costs less than this many times an ordinary yard.</summary>
        private const Double DEAREST_YARD = 8.0;

        /// <summary>A yard that finishes a road or pad is worth this many times more. A half-built road is no use.</summary>
        private const Double RAISED_WORTH = 3.0;

        /// <summary>The loads that finish a road or pad may be this share of the smallest load allowed elsewhere.</summary>
        private const Double RAISED_LOAD = 0.4;

        private readonly Ground _Ground;
        private readonly Machine _Machine;
        private readonly Clearance _Room;
        private readonly FieldLanes _Lanes;
        private readonly Double _StopYards;
        private Double _LeastLoad;
        private readonly Double _CarryRate;

        /// <summary>
        /// How the machine turns round past each station, for each direction. It depends only on the field, so it
        /// is worked out once. An empty list means there is no room.
        /// </summary>
        private readonly Drive[]?[] _Turnround;
        private Double _YardWorth;
        private Pose? _At;
        private Pose? _LastCut;
        private Boolean _RaisedOnly;

        public HaulPlanner(Ground Ground, Machine Machine, Clearance Room, FieldLanes Lanes, Double StopYards, Double LeastLoad)
        {
            _Ground = Ground;
            _Machine = Machine;
            _Room = Room;
            _Lanes = Lanes;
            _StopYards = StopYards;
            _LeastLoad = LeastLoad;
            _Turnround = new Drive[]?[2 * Lanes.First(Lanes.LaneCount)];

            // Carrying a yard one metre further: loaded out, and empty back.
            _CarryRate = (Machine.Haul.CostPerMetre + Machine.Return.CostPerMetre) / Machine.Bowl;
        }

        /// <summary>Why hauling stopped.</summary>
        public String StopReason { get; private set; } = String.Empty;

        public Double AverageBestCarryM { get; private set; }

        public List<Haul> Plan(IProgress<Double>? Progress, CancellationToken Cancel)
        {
            List<Haul> Hauls = new List<Haul>();
            Double Start = Math.Max(1e-6, _Ground.CutLeft(_Machine.Tolerance));
            Boolean Raised = _Ground.Surface.Any(S => S > Ground.FIELD);
            Int32 Refresh = Math.Clamp((Int32)(Start / _Machine.Bowl / 20.0), 5, 150);
            while (true)
            {
                Cancel.ThrowIfCancellationRequested();
                if ((Hauls.Count % Refresh) == 0)
                {
                    DirtGuide Guide = new DirtGuide(_Ground);
                    if (Hauls.Count == 0)
                    {
                        AverageBestCarryM = Guide.AverageCarryM;
                        _YardWorth = DEAREST_YARD * OrdinaryYard(Guide.AverageCarryM);
                    }

                    _Lanes.Measure(Guide);
                }

                Double Left = _Ground.CutLeft(_Machine.Tolerance, _Lanes.Reachable);
                Progress?.Report(1.0 - (Left / Start));
                if (!_RaisedOnly && (Left <= _StopYards))
                {
                    FinishRaised();
                }

                if (_RaisedOnly && !Raised)
                {
                    StopReason = "The stop point was reached.";
                    break;
                }

                Haul? Next = Best();
                if ((Next == null) && Raised && !_RaisedOnly)
                {
                    // The field is done as far as it can be. Whatever dirt is left can still finish the roads and pads.
                    FinishRaised();
                    continue;
                }

                if (Next == null)
                {
                    StopReason = ((Left <= _StopYards) ? "The stop point was reached." : "What is left would take loads smaller than the smallest allowed, or cost far more than it is worth.")
                        + (_RaisedOnly ? " The roads and pads are as finished as the scraper can make them." : String.Empty);
                    break;
                }

                foreach (Run Cut in Next.Cuts)
                {
                    Next.Pieces.Add(_Lanes.Drive(Cut.Lane, Cut.From, Cut.To, true, Cut.Yards));
                }

                foreach (Run Fill in Next.Fills)
                {
                    Next.Pieces.Add(_Lanes.Drive(Fill.Lane, Fill.From, Fill.To, false, Fill.Yards));
                }

                Hauls.Add(Next);
                _LastCut = Entry(Next.Cuts[0]);
                Run Last = Next.Fills[0];
                _At = _Lanes.At(Last.Lane, Last.From, -Last.Direction, _Machine.Lead);
            }

            return Hauls;
        }

        private void FinishRaised()
        {
            _RaisedOnly = true;
            _YardWorth *= RAISED_WORTH;
            _LeastLoad *= RAISED_LOAD;
        }

        /// <summary>Diesel for one yard of a full load that is dug, carried and dumped without trouble.</summary>
        private Double OrdinaryYard(Double CarryM)
        {
            Double PerMetre = _Machine.Blade * _Machine.Lift * Constants.M3_TO_CY;
            Double Dig = _Machine.Cut.CostPerMetre / PerMetre;
            Double Dump = (_Machine.Fill.CostPerMetre + _Machine.Grade.CostPerMetre) / (PerMetre * _Machine.Shrink);
            Double Turns = 2.0 * Math.PI * _Machine.Radius * (_Machine.HaulTurn.CostPerMetre + _Machine.ReturnTurn.CostPerMetre) / _Machine.Bowl;
            return Dig + Dump + Turns + (CarryM * _CarryRate);
        }

        private Haul? Best()
        {
            List<Run> Cuts = Starts(true);
            if (Cuts.Count == 0)
            {
                return null;
            }

            List<Run> Fills = Starts(false).Where(R => CanTurn(R)).ToList();
            if (Fills.Count == 0)
            {
                return null;
            }

            Double[] Score = new Double[Cuts.Count];
            Parallel.For(0, Cuts.Count, I =>
            {
                Double Drive = (_At == null) ? 0.0 : Cheapest(_At.Value, Entry(Cuts[I]), false);
                Score[I] = Drive + Wander(Cuts[I]) + CutScore(Cuts[I]);
            });
            Int32[] Order = Enumerable.Range(0, Cuts.Count).OrderBy(I => Score[I]).ThenBy(I => I).ToArray();
            Int32 Looked = 0;
            Double BestScore = 0.0;
            Haul? Chosen = null;

            // Usually the first batch decides it. Later batches only matter when the machine is boxed in.
            while ((Chosen == null) && (Looked < Order.Length))
            {
                List<(Run Cut, Double Drive)> Batch = new List<(Run Cut, Double Drive)>();
                while ((Batch.Count < CUTS_TRIED) && (Looked < Order.Length))
                {
                    Run Cut = Cuts[Order[Looked]];
                    if (Score[Order[Looked]] >= 0.0)
                    {
                        Looked = Order.Length;
                        break;
                    }

                    Looked += 1;
                    Double Drive = (_At == null) ? 0.0 : Path(_At.Value, Entry(Cut), false).Cost;
                    if (Drive < Double.MaxValue)
                    {
                        Batch.Add((Cut, Drive + Wander(Cut)));
                    }
                }

                (Double Score, Haul? Haul)[] Found = new (Double Score, Haul? Haul)[Batch.Count];
                Parallel.For(0, Batch.Count, new ParallelOptions(), I =>
                {
                    Found[I] = Complete(Batch[I].Cut, Batch[I].Drive, Cuts, Fills);
                });
                foreach ((Double Score, Haul? Haul) Trip in Found)
                {
                    if ((Trip.Haul != null) && (Trip.Score < BestScore))
                    {
                        BestScore = Trip.Score;
                        Chosen = Trip.Haul;
                    }
                }
            }

            return Chosen;
        }

        /// <summary>Builds the best whole trip that starts with one cut. The haul is null when there is none.</summary>
        private (Double Score, Haul? Haul) Complete(Run First, Double Drive, List<Run> Cuts, List<Run> Fills)
        {
            List<Run> Dig = new List<Run> { First };
            Double Score = Drive + CutScore(First);
            Double Load = First.Yards;

            // While roads and pads are being finished, every load either cuts one down or builds one up.
            Boolean Lowering = _RaisedOnly && First.Raised;
            Boolean Raising = _RaisedOnly && !First.Raised;
            while ((Dig.Count < MOST_RUNS) && (Load < FULL * _Machine.Bowl))
            {
                Pose Out = Exit(Dig[^1]);
                Double Best = -1e-6;
                Run? Extra = null;
                foreach (Run Cut in Cuts)
                {
                    if (Lowering && !Cut.Raised)
                    {
                        continue;
                    }

                    Pose In = Entry(Cut);
                    if ((Geometry.Distance(Out.X, Out.Y, In.X, In.Y) > SECOND_CUT_REACH_M) || Dig.Any(R => Clash(R, Cut)))
                    {
                        continue;
                    }

                    Run Part = (Cut.Yards > _Machine.Bowl - Load) ? Longest(Cut.Lane, Cut.From, Cut.Direction, true, _Machine.Bowl - Load) : Cut;
                    if (Part.Yards < LeastRun)
                    {
                        continue;
                    }

                    Double Rest = CutScore(Part);
                    Double Cost = Path(Out, In, true, Best - Rest).Cost;
                    if ((Cost < Double.MaxValue) && (Cost + Rest < Best))
                    {
                        Best = Cost + Rest;
                        Extra = Part;
                    }
                }

                if (Extra == null)
                {
                    break;
                }

                Dig.Add(Extra.Value);
                Load += Extra.Value.Yards;
                Score += Best;
            }

            List<Run> Dump = new List<Run>();
            Double Aboard = Load;
            Pose From = Exit(Dig[^1]);
            while ((Dump.Count < MOST_RUNS) && (Aboard >= LeastRun))
            {
                Double Best = Double.MaxValue;
                Run? Drop = null;
                foreach (Run Fill in Fills)
                {
                    if ((Raising && !Fill.Raised) || Dump.Any(R => Clash(R, Fill)))
                    {
                        continue;
                    }

                    Run Part = (Fill.Yards > Aboard) ? Longest(Fill.Lane, Fill.From, Fill.Direction, false, Aboard) : Fill;
                    if (Part.Yards < LeastRun)
                    {
                        continue;
                    }

                    // What does not fit here has to go somewhere else, which costs about as much as an ordinary yard.
                    Double Rest = (Part.Length * (_Machine.Fill.CostPerMetre + _Machine.Grade.CostPerMetre))
                        - (_CarryRate * Part.Worth)
                        + ((Aboard - Part.Yards) * _YardWorth * 0.25);
                    if (Rest >= Best)
                    {
                        continue;
                    }

                    Double Cost = Path(From, Entry(Part), true, Best - Rest).Cost;
                    if ((Cost < Double.MaxValue) && (Cost + Rest < Best) && CanTurn(Part))
                    {
                        Best = Cost + Rest;
                        Drop = Part;
                    }
                }

                if (Drop == null)
                {
                    break;
                }

                Dump.Add(Drop.Value);
                Aboard -= Drop.Value.Yards;
                Score += Best - (Aboard * _YardWorth * 0.25);
                From = Exit(Drop.Value);
            }

            if (Dump.Count == 0)
            {
                return (0.0, null);
            }

            // Dig only what there was room to dump.
            while (Aboard > 1e-6)
            {
                Run Last = Dig[^1];
                Dig.RemoveAt(Dig.Count - 1);
                if (Last.Yards > Aboard + 1e-6)
                {
                    Run Less = Longest(Last.Lane, Last.From, Last.Direction, true, Last.Yards - Aboard);
                    if (Less.Yards > 1e-6)
                    {
                        Dig.Add(Less);
                    }

                    Score += Aboard * _YardWorth;
                    break;
                }

                Aboard -= Last.Yards;
                Score += Last.Yards * _YardWorth;
                if (Dig.Count == 0)
                {
                    return (0.0, null);
                }
            }

            if ((Dig.Count == 0) || (Score >= 0.0) || (Dig.Sum(R => R.Yards) < _LeastLoad))
            {
                return (0.0, null);
            }

            // A shortened cut has to end where the machine can drive off, so it can come up a little light.
            Double Over = Dump.Sum(R => R.Yards) - Dig.Sum(R => R.Yards);
            if (Over >= Dump[^1].Yards)
            {
                return (0.0, null);
            }

            Dump[^1] = Dump[^1] with { Yards = Dump[^1].Yards - Over };
            List<Drive[]>? Drives = Join(Dig, Dump);
            return (Drives == null) ? (0.0, null) : (Score, new Haul { Cuts = Dig, Fills = Dump, Drives = Drives });
        }

        /// <summary>Joins every run of a trip. Null when any part of it cannot be driven.</summary>
        private List<Drive[]>? Join(List<Run> Cuts, List<Run> Fills)
        {
            List<Drive[]> Drives = new List<Drive[]>();
            Pose? From = _At;
            Boolean Loaded = false;
            Boolean Reach(Pose To)
            {
                if (From == null)
                {
                    Drives.Add(Array.Empty<Drive>());
                    return true;
                }

                (Double Cost, Drive Drive) = Path(From.Value, To, Loaded);
                Drives.Add(new[] { Drive });
                return Cost < Double.MaxValue;
            }

            foreach (Run Cut in Cuts)
            {
                if (!Reach(Entry(Cut)))
                {
                    return null;
                }

                From = Exit(Cut);
                Loaded = true;
            }

            foreach (Run Fill in Fills)
            {
                if (!Reach(Entry(Fill)))
                {
                    return null;
                }

                From = Exit(Fill);
            }

            Loaded = false;
            for (Int32 I = Fills.Count - 1; I >= 0; I -= 1)
            {
                if (I == Fills.Count - 1)
                {
                    Drive[] Round = Turnround(Fills[I]);
                    if (Round.Length == 0)
                    {
                        return null;
                    }

                    Drives.Add(Round);
                }
                else if (!Reach(Exit(Fills[I]).Reversed))
                {
                    return null;
                }

                From = Entry(Fills[I]).Reversed;
            }

            return Drives;
        }

        private Double Wander(in Run Cut)
        {
            if (_LastCut == null)
            {
                return 0.0;
            }

            Pose Start = Entry(Cut);
            Double Away = Geometry.Distance(Start.X, Start.Y, _LastCut.Value.X, _LastCut.Value.Y);
            return WANDER * _Machine.Return.CostPerMetre * Math.Min(ELSEWHERE_M, Away);
        }

        /// <summary>Every cut and dump moves at least this much, so no load is made up of dribs and drabs.</summary>
        private Double LeastRun
        {
            get { return _LeastLoad * Constants.HALF_SCALE; }
        }

        private Double CutScore(in Run Cut)
        {
            return (Cut.Length * _Machine.Cut.CostPerMetre) - (_CarryRate * Cut.Worth) - (_YardWorth * Cut.Work);
        }

        /// <summary>Where the machine must be, and facing, one machine length before a run.</summary>
        private Pose Entry(in Run Run)
        {
            return _Lanes.At(Run.Lane, Run.From, Run.Direction, -_Machine.Lead);
        }

        private Pose Exit(in Run Run)
        {
            return _Lanes.At(Run.Lane, Run.To, Run.Direction, _Machine.Lead);
        }

        /// <summary>True when the machine can turn round past the end of a run and come back over it.</summary>
        private Boolean CanTurn(in Run Run)
        {
            return Turnround(Run).Length > 0;
        }

        private Drive[] Turnround(in Run Run)
        {
            Int32 Key = (2 * (_Lanes.First(Run.Lane) + Run.To)) + ((Run.Direction > 0) ? 1 : 0);
            Drive[]? Known = Volatile.Read(ref _Turnround[Key]);
            if (Known == null)
            {
                Known = FindTurnround(Exit(Run));
                Volatile.Write(ref _Turnround[Key], Known);
            }

            return Known;
        }

        /// <summary>
        /// Turns the machine round onto the line it just left. The usual way swings to both sides of the lane.
        /// Beside a ditch or trees it can be cheaper to drive on, turn in toward the field, and bend back onto the lane.
        /// </summary>
        private Drive[] FindTurnround(Pose Out)
        {
            (Double Best, Drive Direct) = Path(Out, Out.Reversed, false);
            Drive[] Found = (Best < Double.MaxValue) ? new[] { Direct } : Array.Empty<Drive>();
            foreach (Double Side in new[] { -2.0, 2.0, -3.0, 3.0, -4.0, 4.0 })
            {
                foreach (Double Ahead in new[] { 2.0, 3.5, 5.0 })
                {
                    Double X = Out.X + (_Machine.Radius * ((Ahead * Math.Cos(Out.Heading)) - (Side * Math.Sin(Out.Heading))));
                    Double Y = Out.Y + (_Machine.Radius * ((Ahead * Math.Sin(Out.Heading)) + (Side * Math.Cos(Out.Heading))));
                    Pose Middle = new Pose(X, Y, Out.Heading + Math.PI);
                    if (_Room.At(X, Y) < 0.0)
                    {
                        continue;
                    }

                    (Double Cost, Drive First) = Path(Out, Middle, false, Best);
                    if (Cost >= Best)
                    {
                        continue;
                    }

                    (Double Rest, Drive Second) = Path(Middle, Out.Reversed, false, Best - Cost);
                    if ((Rest < Double.MaxValue) && (Cost + Rest < Best))
                    {
                        Best = Cost + Rest;
                        Found = new[] { First, Second };
                    }
                }
            }

            return Found;
        }

        /// <summary>Every place a run could usefully start, with the best run from there.</summary>
        private List<Run> Starts(Boolean Cutting)
        {
            Double[] Work = Cutting ? _Lanes.CutWork : _Lanes.FillWork;
            Int32 Every = (Int32)(START_EVERY_M / FieldLanes.STATION);
            List<Run>[] Found = new List<Run>[_Lanes.LaneCount];
            Parallel.For(0, _Lanes.LaneCount, Lane =>
            {
                List<Run> Runs = new List<Run>();
                Found[Lane] = Runs;
                Int32 First = _Lanes.First(Lane);
                Int32 Count = _Lanes.Stations(Lane);
                for (Int32 Direction = -1; Direction <= 1; Direction += 2)
                {
                    Int32 Unbroken = 0;
                    for (Int32 N = 0; N < Count; N += 1)
                    {
                        Int32 S = (Direction > 0) ? N : Count - 1 - N;
                        if (!(Work[First + S] > 0.0) || !_Lanes.Lead(First + S, -Direction))
                        {
                            Unbroken = 0;
                            continue;
                        }

                        if ((Unbroken % Every) == 0)
                        {
                            Run Run = Longest(Lane, S, Direction, Cutting, _Machine.Bowl);
                            if ((Run.Yards >= LeastRun) && (Run.Work > 0.0))
                            {
                                Runs.Add(Run);
                            }
                        }

                        Unbroken += 1;
                    }
                }
            });
            return Found.SelectMany(R => R).ToList();
        }

        /// <summary>The run from one station that is worth most after its own diesel, moving no more than a limit.</summary>
        private Run Longest(Int32 Lane, Int32 From, Int32 Direction, Boolean Cutting, Double Limit)
        {
            Double[] Yards = Cutting ? _Lanes.CutYards : _Lanes.FillYards;
            Double[] Work = Cutting ? _Lanes.CutWork : _Lanes.FillWork;
            Double[] Worth = Cutting ? _Lanes.CutWorth : _Lanes.FillWorth;
            Double PerStation = FieldLanes.STATION * (Cutting ? _Machine.Cut.CostPerMetre : _Machine.Fill.CostPerMetre + _Machine.Grade.CostPerMetre);
            Int32 First = _Lanes.First(Lane);
            Int32 Count = _Lanes.Stations(Lane);
            Int32 LongestGap = (Int32)(LONGEST_GAP_M / FieldLanes.STATION);
            Run Best = new Run(Lane, From, From, Direction, 0.0, 0.0, 0.0, false);
            if (!_Lanes.Lead(First + From, -Direction))
            {
                return Best;
            }

            Double Total = 0.0;
            Double Real = 0.0;
            Double Raised = 0.0;
            Double Far = 0.0;
            Double Most = 0.0;
            Int32 Gap = 0;
            for (Int32 S = From, N = 1; (S >= 0) && (S < Count); S += Direction, N += 1)
            {
                Int32 K = First + S;
                if (!_Lanes.Pass(K))
                {
                    break;
                }

                Double Take = Math.Min(Yards[K], Limit - Total);
                Double Share = (Yards[K] > 0.0) ? Take / Yards[K] : 0.0;
                Total += Take;
                Real += Work[K] * Share;
                Raised += _Lanes.Raised(K) ? Work[K] * Share : 0.0;
                Far += Worth[K] * Share;
                Gap = (Work[K] > 0.0) ? 0 : Gap + 1;
                if (Gap > LongestGap)
                {
                    break;
                }

                Double Value = (_YardWorth * Real) - (PerStation * N);
                if ((Value > Most) && _Lanes.Lead(K, Direction))
                {
                    Most = Value;
                    Best = new Run(Lane, From, S, Direction, Total, Real, Far, Raised > Real * Constants.HALF_SCALE);
                }

                if (Total >= Limit - 1e-9)
                {
                    break;
                }
            }

            return Best;
        }

        /// <summary>True when two runs would cover some of the same ground.</summary>
        private Boolean Clash(in Run A, in Run B)
        {
            if (A.Lane == B.Lane)
            {
                return Math.Max(Math.Min(A.From, A.To), Math.Min(B.From, B.To)) <= Math.Min(Math.Max(A.From, A.To), Math.Max(B.From, B.To));
            }

            if (_Lanes.SameSet(A.Lane, B.Lane))
            {
                return false;
            }

            Pose P = _Lanes.At(A.Lane, A.From, 1, 0.0);
            Pose Q = _Lanes.At(A.Lane, A.To, 1, 0.0);
            Pose R = _Lanes.At(B.Lane, B.From, 1, 0.0);
            Pose S = _Lanes.At(B.Lane, B.To, 1, 0.0);
            Double Near = Math.Min(
                Math.Min(Geometry.ToSegment(P.X, P.Y, R.X, R.Y, S.X, S.Y), Geometry.ToSegment(Q.X, Q.Y, R.X, R.Y, S.X, S.Y)),
                Math.Min(Geometry.ToSegment(R.X, R.Y, P.X, P.Y, Q.X, Q.Y), Geometry.ToSegment(S.X, S.Y, P.X, P.Y, Q.X, Q.Y)));
            static Boolean Left(Pose A, Pose B, Pose C)
            {
                return ((B.X - A.X) * (C.Y - A.Y)) > ((B.Y - A.Y) * (C.X - A.X));
            }

            return (Near < _Machine.Blade) || ((Left(P, Q, R) != Left(P, Q, S)) && (Left(R, S, P) != Left(R, S, Q)));
        }

        private Double Price(in Drive Drive, Boolean Loaded)
        {
            Gait Straight = Loaded ? _Machine.Haul : _Machine.Return;
            Gait Turning = Loaded ? _Machine.HaulTurn : _Machine.ReturnTurn;
            return ((Drive.Straight + (2.0 * _Machine.Lead)) * Straight.CostPerMetre) + (Drive.Turning * Turning.CostPerMetre);
        }

        /// <summary>Cost of the cheapest drive if nothing were in the way. Never more than the real one.</summary>
        private Double Cheapest(in Pose From, in Pose To, Boolean Loaded)
        {
            Span<Drive> Found = stackalloc Drive[Dubins.SHAPES];
            Int32 Count = Dubins.Between(From, To, _Machine.Radius, Found);
            Double Best = Double.MaxValue;
            for (Int32 I = 0; I < Count; I += 1)
            {
                Best = Math.Min(Best, Price(Found[I], Loaded));
            }

            return Best;
        }

        /// <summary>
        /// The cheapest drive that fits, including the straight leads at both ends.
        /// The cost is the largest number when nothing fits for less than <paramref name="Below"/>.
        /// </summary>
        private (Double Cost, Drive Drive) Path(in Pose From, in Pose To, Boolean Loaded, Double Below = Double.MaxValue)
        {
            Double Air = Geometry.Distance(From.X, From.Y, To.X, To.Y) + (2.0 * _Machine.Lead);
            if (Air * (Loaded ? _Machine.Haul.CostPerMetre : _Machine.Return.CostPerMetre) >= Below)
            {
                return (Double.MaxValue, default);
            }

            Span<Drive> Found = stackalloc Drive[Dubins.SHAPES];
            Span<Double> Cost = stackalloc Double[Dubins.SHAPES];
            Int32 Count = Dubins.Between(From, To, _Machine.Radius, Found);
            for (Int32 I = 0; I < Count; I += 1)
            {
                Cost[I] = Price(Found[I], Loaded);
            }

            for (Int32 Tried = 0; Tried < Count; Tried += 1)
            {
                Int32 Best = -1;
                for (Int32 I = 0; I < Count; I += 1)
                {
                    if ((Cost[I] < Below) && ((Best < 0) || (Cost[I] < Cost[Best])))
                    {
                        Best = I;
                    }
                }

                if (Best < 0)
                {
                    break;
                }

                if (Dubins.Fits(From, Found[Best], _Machine.Radius, _Room))
                {
                    return (Cost[Best], Found[Best]);
                }

                Cost[Best] = Double.MaxValue;
            }

            return (Double.MaxValue, default);
        }
    }
}

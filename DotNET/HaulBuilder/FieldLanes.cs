namespace HaulBuilder
{
    /// <summary>
    /// The field ruled into straight lanes one blade wide, lying side by side.
    /// Open field is ruled square with its longest edges, in both directions. Edges that run at another
    /// angle have a few lanes of their own beside them, and so have the sides of keep-out areas, and each road and pad. Every lane is cut into short stations that know which survey points they cover.
    /// </summary>
    internal sealed class FieldLanes
    {
        /// <summary>Length of one station.</summary>
        public const Double STATION = 0.6;

        /// <summary>
        /// The least share of the ground under the blade that must belong to one surface.
        /// Across the edge of a road the blade would dig into one side to reach the other. Lanes ruled for a road or
        /// pad may hang over its edge, where the spill becomes the side slope.
        /// </summary>
        private const Double ONE_SURFACE = 0.90;

        /// <summary>Runs that meet at a sharper bend than this, in radians, are left to overlap.</summary>
        private const Double SHARPEST_SHARED_BEND = 1.6;

        /// <summary>Keeps survey points from landing exactly on the line between two lanes.</summary>
        private const Double OFF_LINE_M = 0.0013;

        /// <summary>An edge this close to the line between two lanes, all the way along, needs no lanes of its own.</summary>
        private const Double SAME_LINE_M = 0.6;

        /// <summary>A smaller change than this in what rain adds to the worth of a point is not worth measuring again for.</summary>
        private const Double LEAST_CHANGE_M = 5.0;

        private readonly Ground _Ground;
        private readonly Machine _Machine;
        private readonly Clearance _Room;
        private readonly List<LaneSet> _Sets = new List<LaneSet>();
        private readonly Int32[] _SetOfLane;
        private readonly Int32[] _FirstStation;
        private readonly Int32[] _LaneOf;
        private readonly Int32[] _SurfaceOfLane;
        private readonly Int32[] _PointStart;
        private readonly Int32[] _Point;
        private readonly Int32[][] _StationOfPoint;
        private readonly Boolean[] _Open;
        private readonly Boolean[] _FillOpen;
        private readonly Boolean[] _CanOpen;
        private readonly Boolean[] _CanFill;
        private readonly Boolean[] _Raised;
        private readonly Boolean[] _Pass;
        private readonly Boolean[] _LeadAhead;
        private readonly Boolean[] _LeadBehind;

        /// <summary>What rain adds to the worth of cutting and filling each point.</summary>
        private readonly Double[] _CutForRain;
        private readonly Double[] _FillForRain;

        public FieldLanes(Ground Ground, Machine Machine, Clearance Room, IReadOnlyList<LaneGuide> Edges, IReadOnlyList<LaneGuide> Guides)
        {
            _Ground = Ground;
            _Machine = Machine;
            _Room = Room;
            Double Square = DominantHeading(Ground);
            _Sets.Add(LaneSet.OverField(Ground, Machine, Square));
            _Sets.Add(LaneSet.OverField(Ground, Machine, Square + (Math.PI * Constants.HALF_SCALE)));
            List<LaneSet> Whole = _Sets.ToList();
            foreach (LaneGuide Edge in Edges)
            {
                if (!Whole.Any(S => S.RunsAlong(Edge, Machine)))
                {
                    _Sets.Add(LaneSet.Along(Edge, Machine));
                }
            }

            foreach (LaneGuide Guide in Guides)
            {
                _Sets.Add(LaneSet.Along(Guide, Machine));
            }

            LaneCount = _Sets.Sum(S => S.Lanes);
            _SetOfLane = new Int32[LaneCount];
            _SurfaceOfLane = new Int32[LaneCount];
            _FirstStation = new Int32[LaneCount + 1];
            Int32 Lane = 0;
            foreach (LaneSet Set in _Sets)
            {
                Set.FirstLane = Lane;
                for (Int32 K = 0; K < Set.Lanes; K += 1)
                {
                    _SetOfLane[Lane] = _Sets.IndexOf(Set);
                    _SurfaceOfLane[Lane] = Set.Surface;
                    _FirstStation[Lane + 1] = _FirstStation[Lane] + Set.Stations;
                    Lane += 1;
                }
            }

            Int32 Total = _FirstStation[LaneCount];
            CutYards = new Double[Total];
            CutWorth = new Double[Total];
            CutWork = new Double[Total];
            FillYards = new Double[Total];
            FillWorth = new Double[Total];
            FillWork = new Double[Total];
            _Open = new Boolean[Total];
            _FillOpen = new Boolean[Total];
            _Raised = new Boolean[Total];
            _Pass = new Boolean[Total];
            _LeadAhead = new Boolean[Total];
            _LeadBehind = new Boolean[Total];
            _CutForRain = new Double[Ground.Count];
            _FillForRain = new Double[Ground.Count];
            (_StationOfPoint, _PointStart, _Point) = Assign(Total);
            _CanOpen = (Boolean[])_Open.Clone();
            _CanFill = (Boolean[])_FillOpen.Clone();
            Stale = new Boolean[LaneCount];
            Array.Fill(Stale, true);
            _LaneOf = new Int32[Total];
            for (Int32 L = 0; L < LaneCount; L += 1)
            {
                Array.Fill(_LaneOf, L, _FirstStation[L], _FirstStation[L + 1] - _FirstStation[L]);
            }

            Survey(Total);
            ShareBends(Guides);
            Reachable = FindReachable();
        }

        /// <summary>Survey points that some lane can really work: it can be driven onto before them and off after them.</summary>
        public Boolean[] Reachable { get; }

        public Int32 LaneCount { get; }

        /// <summary>Lanes where something has changed since the planner last listed their runs. The planner clears it.</summary>
        public Boolean[] Stale { get; }

        /// <summary>Adds every lane that works a survey point.</summary>
        public void AddLanesOver(Int32 Point, HashSet<Int32> Lanes)
        {
            foreach (Int32[] Station in _StationOfPoint)
            {
                if (Station[Point] >= 0)
                {
                    Lanes.Add(_LaneOf[Station[Point]]);
                }
            }
        }

        /// <summary>Bank yards one pass cuts from each station.</summary>
        public Double[] CutYards { get; }

        /// <summary>Carrying worth of that cut, in yard-metres.</summary>
        public Double[] CutWorth { get; }

        /// <summary>The part of the cut that lies outside the tolerance. Only this is work worth driving to.</summary>
        public Double[] CutWork { get; }

        /// <summary>Bank yards one pass drops on each station.</summary>
        public Double[] FillYards { get; }

        /// <summary>Carrying worth of that fill, in yard-metres.</summary>
        public Double[] FillWorth { get; }

        /// <summary>The part of the fill that lies outside the tolerance.</summary>
        public Double[] FillWork { get; }

        public Int32 First(Int32 Lane)
        {
            return _FirstStation[Lane];
        }

        public Int32 Stations(Int32 Lane)
        {
            return _FirstStation[Lane + 1] - _FirstStation[Lane];
        }

        public Int32 SurfaceOf(Int32 Lane)
        {
            return _SurfaceOfLane[Lane];
        }

        public Double Pitch(Int32 Lane)
        {
            return _Sets[_SetOfLane[Lane]].Pitch;
        }

        /// <summary>The survey points under the blade at a station.</summary>
        public ReadOnlySpan<Int32> PointsAt(Int32 Station)
        {
            return _Point.AsSpan(_PointStart[Station], _PointStart[Station + 1] - _PointStart[Station]);
        }

        /// <summary>True when a station is on a road or pad.</summary>
        public Boolean Raised(Int32 Station)
        {
            return _Raised[Station];
        }

        /// <summary>True when the machine can drive over a station. The blade is lifted where it is not open, to cross a road.</summary>
        public Boolean Pass(Int32 Station)
        {
            return _Pass[Station];
        }

        /// <summary>
        /// True when the machine can drive straight off the end of a lane here, going the given way, and still
        /// has room to turn. By symmetry it can also come in from there.
        /// </summary>
        public Boolean Lead(Int32 Station, Int32 Direction)
        {
            return (Direction > 0) ? _LeadAhead[Station] : _LeadBehind[Station];
        }

        /// <summary>Writes which lanes run where, to make sense of the lane numbers in the trace.</summary>
        public void Describe(DebugTrace Trace)
        {
            foreach (LaneSet Set in _Sets)
            {
                Double Compass = 90.0 - (Set.Heading * Constants.DEGREES_PER_HALF_TURN / Math.PI);
                Trace.Say($"Lanes {Set.FirstLane} to {Set.FirstLane + Set.Lanes - 1}: heading {((Compass % 180.0) + 180.0) % 180.0:F1} deg, {Set.Pitch:F3} m apart, {Set.Stations} stations, surface {Set.Surface}");
            }
        }

        /// <summary>Finds again where the machine can work, after the room has changed.</summary>
        public void Resurvey()
        {
            Array.Copy(_CanOpen, _Open, _Open.Length);
            Array.Copy(_CanFill, _FillOpen, _FillOpen.Length);
            Array.Clear(_LeadAhead);
            Array.Clear(_LeadBehind);
            Survey(_FirstStation[LaneCount]);
        }

        /// <summary>Same direction of travel, whichever way along it.</summary>
        public Boolean SameSet(Int32 LaneA, Int32 LaneB)
        {
            return _SetOfLane[LaneA] == _SetOfLane[LaneB];
        }

        /// <summary>
        /// The machine at a station, facing along the lane. <paramref name="Beyond"/> metres past the end of the
        /// station when positive, or short of its start when negative.
        /// </summary>
        public Pose At(Int32 Lane, Int32 Station, Int32 Direction, Double Beyond)
        {
            LaneSet Set = _Sets[_SetOfLane[Lane]];
            Double Along = Direction * (Beyond + (Math.Sign(Beyond) * STATION * Constants.HALF_SCALE));
            Double U = Set.UMin + ((Station + Constants.HALF_SCALE) * STATION) + Along;
            Double W = Set.WMin + ((Lane - Set.FirstLane + Constants.HALF_SCALE) * Set.Pitch);
            return new Pose((U * Set.Ux) - (W * Set.Uy), (U * Set.Uy) + (W * Set.Ux), (Direction > 0) ? Set.Heading : Set.Heading + Math.PI);
        }

        /// <summary>Measures every station again.</summary>
        public void Measure(DirtGuide Guide)
        {
            Double[] Cut = new Double[_Ground.Count];
            Double[] Fill = new Double[_Ground.Count];
            Parallel.For(0, _Ground.Count, I =>
            {
                Cut[I] = Guide.Cut(_Ground.X[I], _Ground.Y[I]);
                Fill[I] = Guide.Fill(_Ground.X[I], _Ground.Y[I]);
            });
            Array.Fill(Stale, true);
            _CutWorthAt = Cut;
            _FillWorthAt = Fill;
            Parallel.For(0, LaneCount, Lane =>
            {
                for (Int32 K = _FirstStation[Lane]; K < _FirstStation[Lane + 1]; K += 1)
                {
                    Measure(K);
                }
            });
        }

        private Double[] _CutWorthAt = Array.Empty<Double>();
        private Double[] _FillWorthAt = Array.Empty<Double>();

        /// <summary>Takes over what the hollows add to the worth of each point, and measures the stations where that has changed.</summary>
        public void Measure(Hollows Hollows)
        {
            Boolean[] Changed = new Boolean[_LaneOf.Length];
            for (Int32 I = 0; I < _Ground.Count; I += 1)
            {
                (Double Cut, Double Fill) = Hollows.Worth(I);
                if ((Math.Abs(Cut - _CutForRain[I]) < LEAST_CHANGE_M) && (Math.Abs(Fill - _FillForRain[I]) < LEAST_CHANGE_M))
                {
                    continue;
                }

                _CutForRain[I] = Cut;
                _FillForRain[I] = Fill;
                foreach (Int32[] Station in _StationOfPoint)
                {
                    if (Station[I] >= 0)
                    {
                        Changed[Station[I]] = true;
                    }
                }
            }

            Parallel.For(0, LaneCount, Lane =>
            {
                for (Int32 K = _FirstStation[Lane]; K < _FirstStation[Lane + 1]; K += 1)
                {
                    if (Changed[K])
                    {
                        Stale[Lane] = true;
                        Measure(K);
                    }
                }
            });
        }

        /// <summary>
        /// Drives the blade over a lane, cutting or filling until the given yards have moved.
        /// Every lane that crosses it is measured again. Returns each stretch with the blade down, which is one
        /// unless the lane crosses a road.
        /// </summary>
        public List<Piece> Drive(Int32 Lane, Int32 From, Int32 To, Boolean Cutting, Double Yards)
        {
            HashSet<Int32> Changed = new HashSet<Int32>();
            Int32 Direction = (To >= From) ? 1 : -1;
            Double[] Amount = Cutting ? CutYards : FillYards;
            Boolean[] Open = Cutting ? _Open : _FillOpen;
            Double Left = Yards;
            List<Piece> Pieces = new List<Piece>();
            Int32 Down = -1;
            Double Before = Left;
            for (Int32 S = From; ; S += Direction)
            {
                Int32 K = _FirstStation[Lane] + S;
                if (Open[K] && (Down < 0))
                {
                    Down = S;
                    Before = Left;
                }

                if (Amount[K] > 0.0)
                {
                    Double Share = Math.Min(1.0, Left / Amount[K]);
                    for (Int32 N = _PointStart[K]; N < _PointStart[K + 1]; N += 1)
                    {
                        Int32 I = _Point[N];
                        Double Delta = _Ground.Delta[I];
                        if (Cutting && (Delta > 0.0))
                        {
                            _Ground.Delta[I] -= Math.Min(_Machine.Lift, Delta) * Share;
                        }
                        else if (!Cutting && (Delta < 0.0))
                        {
                            _Ground.Delta[I] += Math.Min(_Machine.Lift, -Delta) * Share;
                        }
                        else
                        {
                            continue;
                        }

                        _Ground.Touched.Add(I);
                        foreach (Int32[] Station in _StationOfPoint)
                        {
                            if (Station[I] >= 0)
                            {
                                Changed.Add(Station[I]);
                            }
                        }
                    }

                    Left = Math.Max(0.0, Left - (Amount[K] * Share));
                }

                if ((Down >= 0) && ((S == To) || !Open[K + Direction]))
                {
                    Pieces.Add(new Piece(Down, S, Before - Left));
                    Down = -1;
                }

                if (S == To)
                {
                    break;
                }
            }

            foreach (Int32 K in Changed)
            {
                Stale[_LaneOf[K]] = true;
                Measure(K);
            }

            return Pieces;
        }

        /// <summary>Direction that boxes the field in most tightly, in radians from east.</summary>
        public static Double DominantHeading(Ground Ground)
        {
            // Only the outline matters. Keep the extreme points of each row and column.
            Dictionary<Int32, (Int32 Low, Int32 High)> Rows = new Dictionary<Int32, (Int32 Low, Int32 High)>();
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                Int32 Row = (Int32)(Ground.Y[I] / 2.0);
                if (!Rows.TryGetValue(Row, out (Int32 Low, Int32 High) Ends))
                {
                    Ends = (I, I);
                }

                Rows[Row] = (
                    (Ground.X[I] < Ground.X[Ends.Low]) ? I : Ends.Low,
                    (Ground.X[I] > Ground.X[Ends.High]) ? I : Ends.High);
            }

            Int32[] Edge = Rows.Values.SelectMany(E => new[] { E.Low, E.High }).Distinct().ToArray();
            Double Best = Double.MaxValue;
            Double Heading = 0.0;
            for (Int32 Degree = 0; Degree < 90; Degree += 1)
            {
                (Double Sin, Double Cos) = Math.SinCos(Degree * Math.PI / Constants.DEGREES_PER_HALF_TURN);
                Double Area = (Edge.Max(I => (Ground.X[I] * Cos) + (Ground.Y[I] * Sin)) - Edge.Min(I => (Ground.X[I] * Cos) + (Ground.Y[I] * Sin)))
                    * (Edge.Max(I => (Ground.Y[I] * Cos) - (Ground.X[I] * Sin)) - Edge.Min(I => (Ground.Y[I] * Cos) - (Ground.X[I] * Sin)));
                if (Area < Best - 1e-6)
                {
                    Best = Area;
                    Heading = Degree * Math.PI / Constants.DEGREES_PER_HALF_TURN;
                }
            }

            return Heading;
        }

        private void Measure(Int32 K)
        {
            Double Cut = 0.0;
            Double CutFar = 0.0;
            Double CutReal = 0.0;
            Double Fill = 0.0;
            Double FillFar = 0.0;
            Double FillReal = 0.0;
            for (Int32 N = _PointStart[K]; N < _PointStart[K + 1]; N += 1)
            {
                Int32 I = _Point[N];
                Double Delta = _Ground.Delta[I];
                if (Delta > 0.0)
                {
                    Double Depth = Math.Min(_Machine.Lift, Delta);
                    Cut += Depth;
                    if (Delta > _Machine.Tolerance)
                    {
                        CutReal += Depth;
                        CutFar += Depth * (_CutWorthAt[I] + _CutForRain[I]);
                    }
                }
                else if (Delta < 0.0)
                {
                    Double Depth = Math.Min(_Machine.Lift, -Delta);
                    Fill += Depth;
                    if (Delta < -_Machine.Tolerance)
                    {
                        FillReal += Depth;
                        FillFar += Depth * (_FillWorthAt[I] + _FillForRain[I]);
                    }
                }
            }

            Double Yards = _Ground.YardsPerMetre;
            CutYards[K] = Cut * Yards;
            CutWorth[K] = CutFar * Yards;
            CutWork[K] = CutReal * Yards;
            Yards *= _FillOpen[K] ? _Machine.Shrink : 0.0;
            FillYards[K] = Fill * Yards;
            FillWorth[K] = FillFar * Yards;
            FillWork[K] = FillReal * Yards;
        }

        private (Int32[][] StationOfPoint, Int32[] Start, Int32[] Point) Assign(Int32 Total)
        {
            Int32[][] StationOf = new Int32[_Sets.Count][];
            Parallel.For(0, _Sets.Count, G =>
            {
                LaneSet Set = _Sets[G];
                StationOf[G] = new Int32[_Ground.Count];
                for (Int32 I = 0; I < _Ground.Count; I += 1)
                {
                    Double U = (_Ground.X[I] * Set.Ux) + (_Ground.Y[I] * Set.Uy) - Set.UMin;
                    Double W = (_Ground.Y[I] * Set.Ux) - (_Ground.X[I] * Set.Uy) - Set.WMin;
                    Int32 Lane = (Int32)Math.Floor(W / Set.Pitch);
                    Int32 S = (Int32)Math.Floor(U / STATION);
                    StationOf[G][I] = ((Lane < 0) || (Lane >= Set.Lanes) || (S < 0) || (S >= Set.Stations))
                        ? -1
                        : _FirstStation[Set.FirstLane + Lane] + S;
                }
            });

            // Each station works the surface that most of the ground under it belongs to.
            // Any lane may cut through a road or pad, because the blade follows the design height wherever it is.
            // Only lanes ruled for roads and pads may build them up.
            Int32 Kinds = _Ground.Surface.Max() + 2;
            UInt16[] Under = new UInt16[Total * Kinds];
            foreach (Int32[] Map in StationOf)
            {
                for (Int32 I = 0; I < Map.Length; I += 1)
                {
                    if (Map[I] >= 0)
                    {
                        Under[(Map[I] * Kinds) + _Ground.Surface[I] + 1] += 1;
                    }
                }
            }

            Int32[] Works = new Int32[Total];
            for (Int32 Lane = 0; Lane < LaneCount; Lane += 1)
            {
                Int32 Own = _SurfaceOfLane[Lane];
                for (Int32 K = _FirstStation[Lane]; K < _FirstStation[Lane + 1]; K += 1)
                {
                    // Ground with no survey point under it is taken to be more of the same.
                    Int32 Most = Own + 1;
                    Int32 All = 0;
                    for (Int32 Kind = 0; Kind < Kinds; Kind += 1)
                    {
                        Int32 Here = Under[(K * Kinds) + Kind];
                        All += Here;
                        Most = (Here > Under[(K * Kinds) + Most]) ? Kind : Most;
                    }

                    Works[K] = Most - 1;
                    Boolean Pure = Under[(K * Kinds) + Most] >= ONE_SURFACE * All;
                    _Raised[K] = Works[K] > Ground.FIELD;
                    _Open[K] = (Works[K] != RoadPads.HAND) && (Pure || (_Raised[K] && (Own != Ground.FIELD)));
                    _FillOpen[K] = _Open[K] && (!_Raised[K] || (Own != Ground.FIELD));
                }
            }

            foreach (Int32[] Map in StationOf)
            {
                for (Int32 I = 0; I < Map.Length; I += 1)
                {
                    if ((Map[I] >= 0) && (_Ground.Surface[I] != Works[Map[I]]))
                    {
                        Map[I] = -1;
                    }
                }
            }

            Int32[] Start = new Int32[Total + 1];
            foreach (Int32[] Map in StationOf)
            {
                for (Int32 I = 0; I < Map.Length; I += 1)
                {
                    if ((Map[I] >= 0) && !_Open[Map[I]])
                    {
                        Map[I] = -1;
                    }

                    if (Map[I] >= 0)
                    {
                        Start[Map[I] + 1] += 1;
                    }
                }
            }

            for (Int32 K = 0; K < Total; K += 1)
            {
                Start[K + 1] += Start[K];
            }

            Int32[] Point = new Int32[Start[Total]];
            Int32[] Next = (Int32[])Start.Clone();
            foreach (Int32[] Map in StationOf)
            {
                for (Int32 I = 0; I < Map.Length; I += 1)
                {
                    if (Map[I] >= 0)
                    {
                        Point[Next[Map[I]]++] = I;
                    }
                }
            }

            return (StationOf, Start, Point);
        }

        /// <summary>Finds where the machine can be on a lane, and where it can get on and off.</summary>
        private void Survey(Int32 Total)
        {
            Parallel.For(0, LaneCount, Lane =>
            {
                for (Int32 S = 0; S < Stations(Lane); S += 1)
                {
                    Int32 K = _FirstStation[Lane] + S;
                    Pose Here = At(Lane, S, 1, 0.0);
                    _Pass[K] = _Room.At(Here.X, Here.Y) >= 0.0;
                    _Open[K] &= _Pass[K];
                    _FillOpen[K] &= _Pass[K];
                    if (_Open[K])
                    {
                        _LeadAhead[K] = CanLeave(Here.Ahead(STATION * Constants.HALF_SCALE));
                        _LeadBehind[K] = CanLeave(Here.Reversed.Ahead(STATION * Constants.HALF_SCALE));
                    }
                }
            });
        }

        /// <summary>
        /// Splits the ground at each bend in a road between the two runs that meet there.
        /// Left to overlap, each run fills some of the other's ground. All that is left between them is a slot across
        /// the road, too short to be worth a dump, and water would run out through it.
        /// </summary>
        private void ShareBends(IReadOnlyList<LaneGuide> Guides)
        {
            Int32 First = _Sets.Count - Guides.Count;
            for (Int32 G = 0; G < Guides.Count; G += 1)
            {
                if (Guides[G].Follows < 0)
                {
                    continue;
                }

                LaneGuide From = Guides[Guides[G].Follows];
                LaneSet Before = _Sets[First + Guides[G].Follows];
                LaneSet After = _Sets[First + G];
                Double Bend = Math.IEEERemainder(Guides[G].Heading - From.Heading, 2.0 * Math.PI);
                if (Math.Abs(Bend) > SHARPEST_SHARED_BEND)
                {
                    continue;
                }

                Double Slant = Math.Tan(Bend * Constants.HALF_SCALE);
                Double Spare = Math.Abs(Slant) * _Machine.Blade * Constants.HALF_SCALE;
                for (Int32 K = 0; K < After.Lanes; K += 1)
                {
                    // The line that halves the bend crosses the lanes on the inside of it sooner.
                    Double Left = (K + Constants.HALF_SCALE - (After.Lanes * Constants.HALF_SCALE)) * _Machine.Blade;
                    Int32 Last = Math.Min(Before.Stations - 1, (Int32)Math.Floor(((2.0 * From.HalfLength) - From.Beyond - (Left * Slant) + Spare) / STATION));
                    Int32 Start = Math.Max(0, (Int32)Math.Floor((Guides[G].Beyond + (Left * Slant) - Spare) / STATION));

                    // Where only one of the two can get at the ground, it keeps all of it.
                    if (Works(Before.FirstLane + K, Last) && Works(After.FirstLane + K, Start))
                    {
                        CloseFill(Before.FirstLane + K, Last + 1, Before.Stations - 1);
                        CloseFill(After.FirstLane + K, 0, Start - 1);
                    }
                }
            }
        }

        /// <summary>True when the machine can be driven onto a lane before a station, over it, and off after it.</summary>
        private Boolean Works(Int32 Lane, Int32 Station)
        {
            if ((Station < 0) || (Station >= Stations(Lane)))
            {
                return false;
            }

            Boolean Reaches(Int32 Direction)
            {
                for (Int32 S = Station; (S >= 0) && (S < Stations(Lane)) && _Pass[_FirstStation[Lane] + S]; S += Direction)
                {
                    if (Lead(_FirstStation[Lane] + S, Direction))
                    {
                        return true;
                    }
                }

                return false;
            }

            return Reaches(1) && Reaches(-1);
        }

        /// <summary>Stops a lane building the road over some of its stations. It may still drive over them and cut.</summary>
        private void CloseFill(Int32 Lane, Int32 From, Int32 To)
        {
            for (Int32 K = _FirstStation[Lane] + From; K <= _FirstStation[Lane] + To; K += 1)
            {
                if (_Raised[K])
                {
                    _FillOpen[K] = false;
                    _CanFill[K] = false;
                }
            }
        }

        private Boolean[] FindReachable()
        {
            Boolean[] Result = new Boolean[_Ground.Count];
            for (Int32 Lane = 0; Lane < LaneCount; Lane += 1)
            {
                Int32 End = _FirstStation[Lane + 1];
                Int32 K = _FirstStation[Lane];
                while (K < End)
                {
                    if (!_Pass[K])
                    {
                        K += 1;
                        continue;
                    }

                    Int32 Stop = K;
                    while ((Stop < End) && _Pass[Stop])
                    {
                        Stop += 1;
                    }

                    Int32 On = K;
                    while ((On < Stop) && !_LeadBehind[On])
                    {
                        On += 1;
                    }

                    Int32 Off = Stop - 1;
                    while ((Off >= On) && !_LeadAhead[Off])
                    {
                        Off -= 1;
                    }

                    for (Int32 N = _PointStart[On]; (On <= Off) && (N < _PointStart[Off + 1]); N += 1)
                    {
                        Result[_Point[N]] = true;
                    }

                    K = Stop;
                }
            }

            return Result;
        }

        private Boolean CanLeave(Pose At)
        {
            return CanLeave(At, _Machine, _Room);
        }

        /// <summary>True when the machine can drive straight on from a place for its own length and then has room to turn round.</summary>
        internal static Boolean CanLeave(Pose At, Machine Machine, Clearance Room)
        {
            Double HalfCircle = Math.PI * Machine.Radius;
            if (!Dubins.Sweep(ref At, 0, Machine.Lead, Machine.Radius, Room))
            {
                return false;
            }

            Pose Left = At;
            Pose Right = At;
            return Dubins.Sweep(ref Left, 1, HalfCircle, Machine.Radius, Room)
                || Dubins.Sweep(ref Right, -1, HalfCircle, Machine.Radius, Room);
        }

        /// <summary>Parallel lanes at one heading.</summary>
        private sealed class LaneSet
        {
            private LaneSet(Double Heading)
            {
                this.Heading = Heading;
                (Uy, Ux) = Math.SinCos(Heading);
            }

            public Double Heading { get; }

            public Double Ux { get; }

            public Double Uy { get; }

            public Double UMin { get; private init; }

            public Double WMin { get; private init; }

            /// <summary>Distance between lane centres. Never more than the blade.</summary>
            public Double Pitch { get; private init; }

            public Int32 Lanes { get; private init; }

            public Int32 Stations { get; private init; }

            public Int32 Surface { get; private init; }

            public Int32 FirstLane { get; set; }

            public static LaneSet OverField(Ground Ground, Machine Machine, Double Heading)
            {
                (Double Uy, Double Ux) = Math.SinCos(Heading);
                Double UMin = Double.MaxValue;
                Double UMax = Double.MinValue;
                Double WMin = Double.MaxValue;
                Double WMax = Double.MinValue;
                for (Int32 I = 0; I < Ground.Count; I += 1)
                {
                    Double U = (Ground.X[I] * Ux) + (Ground.Y[I] * Uy);
                    Double W = (Ground.Y[I] * Ux) - (Ground.X[I] * Uy);
                    UMin = Math.Min(UMin, U);
                    UMax = Math.Max(UMax, U);
                    WMin = Math.Min(WMin, W);
                    WMax = Math.Max(WMax, W);
                }

                Double Half = Ground.Spacing * Constants.HALF_SCALE;
                Double Span = WMax - WMin + (2.0 * Half);

                // Close the lanes up a touch so the last one ends on the field edge.
                Int32 Lanes = Math.Max(1, (Int32)Math.Ceiling((Span / Machine.Blade) - 1e-6));
                return new LaneSet(Heading)
                {
                    UMin = UMin - Half - OFF_LINE_M,
                    WMin = WMin - Half - OFF_LINE_M,
                    Pitch = Span / Lanes,
                    Lanes = Lanes,
                    Stations = (Int32)Math.Ceiling((UMax - UMin + (2.0 * Half)) / STATION),
                    Surface = Ground.FIELD,
                };
            }

            /// <summary>True when the outside of an edge's lanes lies on the line between two of these lanes already.</summary>
            public Boolean RunsAlong(LaneGuide Edge, Machine Machine)
            {
                (Double Sin, Double Cos) = Math.SinCos(Edge.Heading);
                Double Out = Edge.Lanes * Machine.Blade * Constants.HALF_SCALE;
                Double Line(Double Along)
                {
                    Double X = Edge.X + (Out * Sin) + (Along * Cos);
                    Double Y = Edge.Y - (Out * Cos) + (Along * Sin);
                    return ((Y * Ux) - (X * Uy) - WMin) / Pitch;
                }

                Double From = Line(-Edge.HalfLength);
                Double To = Line(Edge.HalfLength);
                Double Nearest = Math.Round((From + To) * Constants.HALF_SCALE);
                return Math.Max(Math.Abs(From - Nearest), Math.Abs(To - Nearest)) * Pitch <= SAME_LINE_M;
            }

            public static LaneSet Along(LaneGuide Guide, Machine Machine)
            {
                (Double Uy, Double Ux) = Math.SinCos(Guide.Heading);
                Double U = (Guide.X * Ux) + (Guide.Y * Uy);
                Double W = (Guide.Y * Ux) - (Guide.X * Uy);
                return new LaneSet(Guide.Heading)
                {
                    UMin = U - Guide.HalfLength - OFF_LINE_M,
                    WMin = W - (Guide.Lanes * Machine.Blade * Constants.HALF_SCALE) - OFF_LINE_M,
                    Pitch = Machine.Blade,
                    Lanes = Guide.Lanes,
                    Stations = Math.Max(1, (Int32)Math.Ceiling(2.0 * Guide.HalfLength / STATION)),
                    Surface = Guide.Surface,
                };
            }
        }
    }
}

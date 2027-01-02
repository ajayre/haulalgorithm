namespace HaulBuilder
{
    /// <summary>
    /// How much room the machine has at any place. Zero or more is somewhere it may drive.
    /// The field edge, wells and keep-out areas are all in this one map.
    /// </summary>
    internal sealed class Clearance
    {
        private const Double CELL = 0.5;

        /// <summary>The field is taken to reach this many survey spacings past the last survey points.</summary>
        internal const Double BEYOND_SPACINGS = 1.3;

        /// <summary>A gap in the survey smaller than this is missing data. A bigger one is something to stay out of.</summary>
        private const Double SMALLEST_HOLE_M2 = 30.0;

        /// <summary>The outer lane may sit this far off square with the field edge.</summary>
        private const Double EDGE_SLACK_M = 0.6;

        /// <summary>Room with nothing parked in the field.</summary>
        private readonly Single[] _Bare;

        /// <summary>Distance to the field edge.</summary>
        private readonly Single[] _Edge;

        /// <summary>Room now, beside the pivot arm where it is parked.</summary>
        private Single[] _Room;
        private readonly Int32 _Width;
        private readonly Int32 _Height;
        private readonly Double _Margin;

        public Clearance(
            Ground Ground,
            Machine Machine,
            Double LeaveM,
            IEnumerable<List<(Double X, Double Y)>> KeepOut,
            IEnumerable<(Double X, Double Y, Double Radius)> Wells)
        {
            _Margin = LeaveM + 20.0;
            _Width = (Int32)((Ground.X.Max() + (2.0 * _Margin)) / CELL) + 1;
            _Height = (Int32)((Ground.Y.Max() + (2.0 * _Margin)) / CELL) + 1;
            Int32 Size = _Width * _Height;
            Boolean[] Surveyed = new Boolean[Size];
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                Surveyed[Index(Ground.X[I], Ground.Y[I])] = true;
            }

            Single[] ToSurvey = DistanceTo(Surveyed);
            Boolean[] Outside = new Boolean[Size];
            for (Int32 K = 0; K < Size; K += 1)
            {
                Outside[K] = ToSurvey[K] > (Ground.Spacing * BEYOND_SPACINGS);
            }

            Boolean[] Hole = Holes(Outside);
            Boolean[] Field = new Boolean[Size];
            for (Int32 K = 0; K < Size; K += 1)
            {
                Field[K] = !Outside[K];
            }

            Single[] In = DistanceTo(Outside);
            Single[] Out = DistanceTo(Field);
            Single[] ToHole = DistanceTo(Hole);
            _Room = new Single[Size];
            List<List<(Double X, Double Y)>> Rings = KeepOut
                .Select(Ring => Ring.Select(P => (P.X - Ground.OriginX, P.Y - Ground.OriginY)).ToList())
                .ToList();
            KeepOuts = Rings;
            List<(Double X, Double Y, Double Radius)> Casings = Wells.ToList();

            // Neither the wheels nor the blade may reach into a keep-out area.
            Double Half = Math.Max(Machine.HalfWidth, Machine.Blade * Constants.HALF_SCALE);
            Double Edge = LeaveM - ((Machine.Blade * Constants.HALF_SCALE) - EDGE_SLACK_M);
            Parallel.For(0, _Height, Row =>
            {
                for (Int32 Column = 0; Column < _Width; Column += 1)
                {
                    Int32 K = (Row * _Width) + Column;
                    Double X = ((Column + 0.5) * CELL) - _Margin;
                    Double Y = ((Row + 0.5) * CELL) - _Margin;
                    Double Room = (Outside[K] ? -Out[K] : In[K]) + Edge;
                    Room = Math.Min(Room, ToHole[K] - Machine.HalfWidth);
                    foreach (List<(Double X, Double Y)> Ring in Rings)
                    {
                        Room = Math.Min(Room, Geometry.DistanceOutside(X, Y, Ring) - Half);
                    }

                    foreach ((Double X, Double Y, Double Radius) Well in Casings)
                    {
                        Room = Math.Min(Room, Geometry.Distance(X, Y, Well.X, Well.Y) - Well.Radius);
                    }

                    _Room[K] = (Single)Room;
                }
            });
            _Bare = _Room;
            _Edge = In;
        }

        /// <summary>The corners of each keep-out area, on the same origin as the ground.</summary>
        public IReadOnlyList<List<(Double X, Double Y)>> KeepOuts { get; }

        /// <summary>Metres from a place in the field to its edge.</summary>
        public Double ToEdge(Double X, Double Y)
        {
            Int32 Column = (Int32)((X + _Margin) / CELL);
            Int32 Row = (Int32)((Y + _Margin) / CELL);
            return ((X < -_Margin) || (Y < -_Margin) || (Column >= _Width) || (Row >= _Height)) ? 0.0 : _Edge[(Row * _Width) + Column];
        }

        /// <summary>The outer edge of each part of the field, going round with the field on the left.</summary>
        public List<List<(Double X, Double Y)>> Outlines()
        {
            Boolean In(Int32 Column, Int32 Row)
            {
                return (Column >= 0) && (Row >= 0) && (Column < _Width) && (Row < _Height) && (_Edge[(Row * _Width) + Column] > 0.0f);
            }

            // Every side of a cell that has the field on one side only, by the corner it starts from.
            Int32 Across = _Width + 1;
            SortedDictionary<Int32, List<Int32>> Sides = new SortedDictionary<Int32, List<Int32>>();
            void Side(Int32 FromColumn, Int32 FromRow, Int32 ToColumn, Int32 ToRow)
            {
                Int32 From = (FromRow * Across) + FromColumn;
                if (!Sides.TryGetValue(From, out List<Int32>? Ends))
                {
                    Ends = new List<Int32>();
                    Sides[From] = Ends;
                }

                Ends.Add((ToRow * Across) + ToColumn);
            }

            for (Int32 Row = 0; Row < _Height; Row += 1)
            {
                for (Int32 Column = 0; Column < _Width; Column += 1)
                {
                    if (!In(Column, Row))
                    {
                        continue;
                    }

                    if (!In(Column, Row - 1))
                    {
                        Side(Column, Row, Column + 1, Row);
                    }

                    if (!In(Column + 1, Row))
                    {
                        Side(Column + 1, Row, Column + 1, Row + 1);
                    }

                    if (!In(Column, Row + 1))
                    {
                        Side(Column + 1, Row + 1, Column, Row + 1);
                    }

                    if (!In(Column - 1, Row))
                    {
                        Side(Column, Row + 1, Column, Row);
                    }
                }
            }

            List<List<(Double X, Double Y)>> Rings = new List<List<(Double X, Double Y)>>();
            foreach (Int32 Start in Sides.Keys)
            {
                while (Sides[Start].Count > 0)
                {
                    List<(Double X, Double Y)> Ring = new List<(Double X, Double Y)>();
                    Double Twice = 0.0;
                    Int32 At = Start;
                    do
                    {
                        List<Int32> Ends = Sides[At];
                        Int32 Next = Ends[^1];
                        Ends.RemoveAt(Ends.Count - 1);
                        (Double X, Double Y) Here = (((At % Across) * CELL) - _Margin, ((At / Across) * CELL) - _Margin);
                        (Double X, Double Y) There = (((Next % Across) * CELL) - _Margin, ((Next / Across) * CELL) - _Margin);
                        Twice += (Here.X * There.Y) - (There.X * Here.Y);
                        Ring.Add(Here);
                        At = Next;
                    }
                    while (At != Start);

                    // Going round the other way it is a hole in the field.
                    if (Twice > 0.0)
                    {
                        Rings.Add(Ring);
                    }
                }
            }

            return Rings;
        }

        /// <summary>Takes the room beside the pivot arm out of the map, with the arm at one bearing.</summary>
        public void Park(PivotArm Arm, Double BearingDeg)
        {
            Single[] Now = new Single[_Bare.Length];
            Parallel.For(0, _Height, Row =>
            {
                for (Int32 Column = 0; Column < _Width; Column += 1)
                {
                    Int32 K = (Row * _Width) + Column;
                    Now[K] = Math.Min(_Bare[K], (Single)Arm.Room(((Column + 0.5) * CELL) - _Margin, ((Row + 0.5) * CELL) - _Margin, BearingDeg));
                }
            });
            _Room = Now;
        }

        /// <summary>Forgets the pivot arm.</summary>
        public void Unpark()
        {
            _Room = _Bare;
        }

        /// <summary>Metres of room at a place. Below zero the machine may not be there.</summary>
        public Double At(Double X, Double Y)
        {
            Int32 Column = (Int32)((X + _Margin) / CELL);
            Int32 Row = (Int32)((Y + _Margin) / CELL);
            return ((X < -_Margin) || (Y < -_Margin) || (Column >= _Width) || (Row >= _Height))
                ? -1.0
                : _Room[(Row * _Width) + Column];
        }

        private Int32 Index(Double X, Double Y)
        {
            return ((Int32)((Y + _Margin) / CELL) * _Width) + (Int32)((X + _Margin) / CELL);
        }

        /// <summary>Marks big gaps in the survey that the field surrounds, and clears small ones from <paramref name="Outside"/>.</summary>
        private Boolean[] Holes(Boolean[] Outside)
        {
            Boolean[] Hole = new Boolean[Outside.Length];
            Boolean[] Seen = new Boolean[Outside.Length];
            Stack<Int32> Open = new Stack<Int32>();
            for (Int32 Seed = 0; Seed < Outside.Length; Seed += 1)
            {
                if (!Outside[Seed] || Seen[Seed])
                {
                    continue;
                }

                List<Int32> Patch = new List<Int32>();
                Boolean Border = false;
                Seen[Seed] = true;
                Open.Push(Seed);
                while (Open.Count > 0)
                {
                    Int32 K = Open.Pop();
                    Patch.Add(K);
                    Int32 Column = K % _Width;
                    Int32 Row = K / _Width;
                    if ((Column == 0) || (Row == 0) || (Column == _Width - 1) || (Row == _Height - 1))
                    {
                        Border = true;
                        continue;
                    }

                    foreach (Int32 Next in new[] { K - 1, K + 1, K - _Width, K + _Width })
                    {
                        if (Outside[Next] && !Seen[Next])
                        {
                            Seen[Next] = true;
                            Open.Push(Next);
                        }
                    }
                }

                if (Border)
                {
                    // The patch reached the edge of the map, so it is the world outside. Finish marking it seen.
                    continue;
                }

                Boolean Big = Patch.Count * CELL * CELL >= SMALLEST_HOLE_M2;
                foreach (Int32 K in Patch)
                {
                    Hole[K] = Big;
                    Outside[K] = Big;
                }
            }

            return Hole;
        }

        /// <summary>Exact distance from every map cell to the nearest marked one, in metres.</summary>
        private Single[] DistanceTo(Boolean[] Marked)
        {
            const Double FAR = 1e12;
            Double[] Square = new Double[Marked.Length];
            for (Int32 K = 0; K < Marked.Length; K += 1)
            {
                Square[K] = Marked[K] ? 0.0 : FAR;
            }

            Parallel.For(0, _Width, Column => Envelope(Square, Column, _Width, _Height));
            Parallel.For(0, _Height, Row => Envelope(Square, Row * _Width, 1, _Width));
            Single[] Result = new Single[Marked.Length];
            for (Int32 K = 0; K < Marked.Length; K += 1)
            {
                Result[K] = (Single)Math.Min(1e5, Math.Sqrt(Square[K]) * CELL);
            }

            return Result;
        }

        /// <summary>One line of the Felzenszwalb distance transform.</summary>
        private static void Envelope(Double[] F, Int32 First, Int32 Step, Int32 Count)
        {
            Double[] Value = new Double[Count];
            for (Int32 I = 0; I < Count; I += 1)
            {
                Value[I] = F[First + (I * Step)];
            }

            Int32[] Site = new Int32[Count];
            Double[] Bound = new Double[Count + 1];
            Int32 K = 0;
            Bound[0] = Double.NegativeInfinity;
            Bound[1] = Double.PositiveInfinity;
            for (Int32 Q = 1; Q < Count; Q += 1)
            {
                Double S;
                while (true)
                {
                    Int32 V = Site[K];
                    S = ((Value[Q] + ((Double)Q * Q)) - (Value[V] + ((Double)V * V))) / (2.0 * (Q - V));
                    if ((S > Bound[K]) || (K == 0))
                    {
                        break;
                    }

                    K -= 1;
                }

                if (S > Bound[K])
                {
                    K += 1;
                }

                Site[K] = Q;
                Bound[K] = (K == 0) ? Double.NegativeInfinity : S;
                Bound[K + 1] = Double.PositiveInfinity;
            }

            K = 0;
            for (Int32 Q = 0; Q < Count; Q += 1)
            {
                while (Bound[K + 1] < Q)
                {
                    K += 1;
                }

                Double Gap = Q - Site[K];
                F[First + (Q * Step)] = (Gap * Gap) + Value[Site[K]];
            }
        }
    }

    /// <summary>Plane geometry.</summary>
    internal static class Geometry
    {
        public static Double Distance(Double Ax, Double Ay, Double Bx, Double By)
        {
            return Math.Sqrt(((Bx - Ax) * (Bx - Ax)) + ((By - Ay) * (By - Ay)));
        }

        /// <summary>Distance from a point to a segment.</summary>
        public static Double ToSegment(Double Px, Double Py, Double Ax, Double Ay, Double Bx, Double By)
        {
            Double Dx = Bx - Ax;
            Double Dy = By - Ay;
            Double Square = (Dx * Dx) + (Dy * Dy);
            Double T = (Square > 0.0) ? Math.Clamp((((Px - Ax) * Dx) + ((Py - Ay) * Dy)) / Square, 0.0, 1.0) : 0.0;
            return Distance(Px, Py, Ax + (T * Dx), Ay + (T * Dy));
        }

        /// <summary>Distance to a ring. Zero or below when the point is inside it.</summary>
        public static Double DistanceOutside(Double X, Double Y, List<(Double X, Double Y)> Ring)
        {
            Double Nearest = Double.MaxValue;
            Boolean Inside = false;
            for (Int32 I = 0; I < Ring.Count; I += 1)
            {
                (Double X, Double Y) A = Ring[I];
                (Double X, Double Y) B = Ring[(I + 1) % Ring.Count];
                Nearest = Math.Min(Nearest, ToSegment(X, Y, A.X, A.Y, B.X, B.Y));
                if (((A.Y > Y) != (B.Y > Y)) && (X < (((B.X - A.X) * (Y - A.Y) / (B.Y - A.Y)) + A.X)))
                {
                    Inside = !Inside;
                }
            }

            return Inside ? -Nearest : Nearest;
        }
    }
}

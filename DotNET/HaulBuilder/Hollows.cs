namespace HaulBuilder
{
    /// <summary>
    /// Finds the hollows that rain cannot run out of while the field is half done, and says what they are worth.
    /// Filling one is worth more than its dirt, digging it deeper is worth less, and cutting through the ground that
    /// holds the water in is worth more. Worth is in metres of carrying, like everything the planner weighs.
    /// Water leaves the field at its exits, or at every edge when no exits are given.
    /// </summary>
    internal sealed class Hollows
    {
        /// <summary>Worth of filling a hollow.</summary>
        private const Double FILL_M = 300.0;

        /// <summary>Cost of digging a hollow deeper.</summary>
        private const Double DEEPEN_M = 200.0;

        /// <summary>Worth of cutting the way out of a hollow.</summary>
        private const Double WAY_OUT_M = 300.0;

        /// <summary>Shallower hollows than this do not count, and from the second depth on they count in full.</summary>
        private const Double SHALLOW_M = 0.01;
        private const Double IN_FULL_M = 0.06;

        /// <summary>A way out is only looked for when the hollow is this deep, and this large where it is over the edge depth.</summary>
        private const Double WAY_OUT_DEPTH_M = 0.05;
        private const Double WAY_OUT_EDGE_M = 0.025;
        private const Double WAY_OUT_AREA_M2 = 60.0;

        /// <summary>The way out goes on for as long as the ground is this much higher than the bottom, and ends where it is this much lower.</summary>
        private const Double LEVEL_M = 0.02;

        /// <summary>Survey points across a block.</summary>
        private const Double BLOCK_POINTS = 2.0;

        private readonly Ground _Ground;

        /// <summary>Surveyed height of each point, less where it stood against its design when planning began.</summary>
        private readonly Double[] _Base;
        private readonly Int32 _Width;
        private readonly Int32[] _BlockOf;
        private readonly Int32[] _Points;
        private readonly Int32[] _Around;

        /// <summary>Blocks where water runs off the field.</summary>
        private readonly Int32[] _Edge;
        private readonly Double _BlockArea;
        private readonly Double[] _Cut;
        private readonly Double[] _Fill;

        public Hollows(Ground Ground, IReadOnlyList<List<(Double X, Double Y)>> Exits)
        {
            Double Size = BLOCK_POINTS * Ground.Spacing;
            _Ground = Ground;
            _Base = Enumerable.Range(0, Ground.Count).Select(I => Ground.Surveyed[I] - Ground.Delta[I]).ToArray();
            _BlockArea = Size * Size;

            // One empty block all round, so that no block has to look past the end of the map.
            _Width = (Int32)(Ground.X.Max() / Size) + 3;
            Int32 Count = _Width * ((Int32)(Ground.Y.Max() / Size) + 3);
            _BlockOf = Enumerable.Range(0, Ground.Count)
                .Select(I => (((Int32)(Ground.Y[I] / Size) + 1) * _Width) + (Int32)(Ground.X[I] / Size) + 1)
                .ToArray();
            _Around = new[] { 1, -1, _Width, -_Width, _Width + 1, _Width - 1, 1 - _Width, -1 - _Width };
            _Points = new Int32[Count];
            foreach (Int32 Block in _BlockOf)
            {
                _Points[Block] += 1;
            }

            Boolean[] Outside = FindOutside();
            _Edge = Enumerable.Range(0, Count).Where(K => (_Points[K] > 0) && _Around.Any(A => Outside[K + A])).ToArray();
            if (Exits.Any(Exit => Exit.Count > 0))
            {
                _Edge = FindExits(Exits, Size);
            }

            _Cut = new Double[Count];
            _Fill = new Double[Count];
        }

        /// <summary>The surveyed block nearest to each place along the exits.</summary>
        private Int32[] FindExits(IReadOnlyList<List<(Double X, Double Y)>> Exits, Double Size)
        {
            Int32[] Blocks = Enumerable.Range(0, _Points.Length).Where(K => _Points[K] > 0).ToArray();
            SortedSet<Int32> Found = new SortedSet<Int32>();
            foreach (List<(Double X, Double Y)> Exit in Exits.Where(Exit => Exit.Count > 0))
            {
                for (Int32 V = 0; V < Exit.Count; V += 1)
                {
                    (Double X, Double Y) From = Exit[Math.Max(0, V - 1)];
                    Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Geometry.Distance(From.X, From.Y, Exit[V].X, Exit[V].Y) / Size));
                    for (Int32 Step = 1; Step <= Steps; Step += 1)
                    {
                        Double X = From.X + ((Exit[V].X - From.X) * Step / Steps) - _Ground.OriginX;
                        Double Y = From.Y + ((Exit[V].Y - From.Y) * Step / Steps) - _Ground.OriginY;
                        Found.Add(Blocks.MinBy(K => Geometry.Distance(((K % _Width) - 0.5) * Size, ((K / _Width) - 0.5) * Size, X, Y)));
                    }
                }
            }

            return Found.ToArray();
        }

        /// <summary>What rain adds to the worth of cutting and of filling a point, in metres of carrying.</summary>
        public (Double Cut, Double Fill) Worth(Int32 Point)
        {
            Int32 Block = _BlockOf[Point];
            return (_Cut[Block], _Fill[Block]);
        }

        /// <summary>Looks at the ground as it is now.</summary>
        public void Look()
        {
            Double[] Height = Heights();
            (Double[] Water, Int32[] Downstream) = Flood(Height);
            Boolean[] WayOut = WaysOut(Height, Water, Downstream);
            for (Int32 K = 0; K < Height.Length; K += 1)
            {
                Double Share = (_Points[K] > 0) ? Math.Clamp((Water[K] - Height[K] - SHALLOW_M) / (IN_FULL_M - SHALLOW_M), 0.0, 1.0) : 0.0;
                _Fill[K] = FILL_M * Share;
                _Cut[K] = (WayOut[K] ? WAY_OUT_M : 0.0) - (DEEPEN_M * Share);
            }
        }

        /// <summary>Blocks without survey points that lie outside the field. Gaps inside it do not drain.</summary>
        private Boolean[] FindOutside()
        {
            Boolean[] Outside = new Boolean[_Points.Length];
            Stack<Int32> Next = new Stack<Int32>();
            Outside[0] = true;
            Next.Push(0);
            while (Next.Count > 0)
            {
                Int32 At = Next.Pop();
                foreach (Int32 K in new[] { At + 1, At - 1, At + _Width, At - _Width })
                {
                    if ((K >= 0) && (K < Outside.Length) && (_Points[K] == 0) && !Outside[K])
                    {
                        Outside[K] = true;
                        Next.Push(K);
                    }
                }
            }

            return Outside;
        }

        /// <summary>Average height of the ground in each block.</summary>
        private Double[] Heights()
        {
            Double[] Height = new Double[_Points.Length];
            for (Int32 I = 0; I < _Ground.Count; I += 1)
            {
                Height[_BlockOf[I]] += _Base[I] + _Ground.Delta[I];
            }

            for (Int32 K = 0; K < Height.Length; K += 1)
            {
                Height[K] /= Math.Max(1, _Points[K]);
            }

            return Height;
        }

        /// <summary>
        /// The height water would stand at in each block if it rained until everything ran over, and the block it runs to next.
        /// The lowest way in from the edge is found first, so each block is reached over the lowest ground there is.
        /// </summary>
        private (Double[] Water, Int32[] Downstream) Flood(Double[] Height)
        {
            Double[] Water = new Double[Height.Length];
            Int32[] Downstream = new Int32[Height.Length];
            Boolean[] Reached = new Boolean[Height.Length];
            Array.Fill(Downstream, -1);
            PriorityQueue<Int32, Double> Next = new PriorityQueue<Int32, Double>();
            foreach (Int32 K in _Edge)
            {
                Water[K] = Height[K];
                Reached[K] = true;
                Next.Enqueue(K, Water[K]);
            }

            while (Next.TryDequeue(out Int32 At, out Double Level))
            {
                foreach (Int32 Step in _Around)
                {
                    Int32 K = At + Step;
                    if ((_Points[K] > 0) && !Reached[K])
                    {
                        Reached[K] = true;
                        Water[K] = Math.Max(Level, Height[K]);
                        Downstream[K] = At;
                        Next.Enqueue(K, Water[K]);
                    }
                }
            }

            return (Water, Downstream);
        }

        /// <summary>Marks the high ground between the bottom of each large hollow and somewhere lower, and the blocks beside it.</summary>
        private Boolean[] WaysOut(Double[] Height, Double[] Water, Int32[] Downstream)
        {
            Boolean[] WayOut = new Boolean[Height.Length];
            Boolean[] Seen = new Boolean[Height.Length];
            Stack<Int32> Next = new Stack<Int32>();
            IEnumerable<Int32> Deepest = Enumerable.Range(0, Height.Length)
                .Where(K => (_Points[K] > 0) && (Water[K] - Height[K] > WAY_OUT_DEPTH_M))
                .OrderByDescending(K => Water[K] - Height[K]);
            foreach (Int32 Bottom in Deepest)
            {
                if (Seen[Bottom])
                {
                    continue;
                }

                Int32 Blocks = 0;
                Seen[Bottom] = true;
                Next.Push(Bottom);
                while (Next.Count > 0)
                {
                    Int32 At = Next.Pop();
                    Blocks += 1;
                    foreach (Int32 Step in _Around)
                    {
                        Int32 K = At + Step;
                        if ((_Points[K] > 0) && !Seen[K] && (Water[K] - Height[K] > WAY_OUT_EDGE_M))
                        {
                            Seen[K] = true;
                            Next.Push(K);
                        }
                    }
                }

                if (Blocks * _BlockArea < WAY_OUT_AREA_M2)
                {
                    continue;
                }

                for (Int32 At = Bottom; (At >= 0) && (Height[At] >= Height[Bottom] - LEVEL_M); At = Downstream[At])
                {
                    if (Height[At] > Height[Bottom] + LEVEL_M)
                    {
                        WayOut[At] = true;
                        foreach (Int32 Step in _Around)
                        {
                            WayOut[At + Step] = true;
                        }
                    }
                }
            }

            return WayOut;
        }
    }
}

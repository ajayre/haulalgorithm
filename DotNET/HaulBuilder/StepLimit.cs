namespace HaulBuilder
{
    /// <summary>
    /// Keeps the field level while it is worked. A lane that would end up too far below the ground round it is not cut
    /// again until that ground has come down as well, and a lane is not filled too far above the ground round it.
    /// Heights are above or below the finished field, so the slope of the field itself does not count.
    /// Roads and pads may be built up past the limit, because they are meant to stand above the field. They are cut down
    /// through high ground like the rest of it.
    /// </summary>
    internal sealed class StepLimit
    {
        /// <summary>A block needs this share of its survey points, so slivers at the field edge do not count.</summary>
        private const Double ENOUGH = 0.3;

        /// <summary>The limit never stops a second pass, or nothing could be started.</summary>
        private const Double LEAST_PASSES = 2.0;

        /// <summary>A whole number of passes may miss the limit by this much, so five passes of 61 mm still make a foot.</summary>
        private const Double SLACK_M = 0.001;

        private readonly Ground _Ground;
        private readonly FieldLanes _Lanes;
        private readonly Double _MostBefore;
        private readonly Int32 _Width;
        private readonly Int32 _Height;
        private readonly Int32[] _Block;
        private readonly Double _LeastPoints;

        /// <summary>Highest and lowest ground round each block.</summary>
        private readonly Double[] _Highest;
        private readonly Double[] _Lowest;

        /// <summary>Average height of each block itself. Not a number where it has too few points.</summary>
        private readonly Double[] _High;
        private readonly Double[] _Low;

        /// <summary>The survey points of each block, in order, and the lanes that work it.</summary>
        private readonly Int32[] _Start;
        private readonly Int32[] _Point;
        private readonly Int32[][] _LanesOver;

        public StepLimit(Ground Ground, Machine Machine, FieldLanes Lanes)
        {
            _Ground = Ground;
            _Lanes = Lanes;
            Limits = Machine.MaxStep > 0.0;

            // What a lane may be off by before a pass, so that it is within the limit after it.
            _MostBefore = Math.Max(Machine.MaxStep, LEAST_PASSES * Machine.Lift) - Machine.Lift + SLACK_M;
            _Width = (Int32)(Ground.X.Max() / Machine.Blade) + 1;
            _Height = (Int32)(Ground.Y.Max() / Machine.Blade) + 1;
            _Block = Enumerable.Range(0, Ground.Count)
                .Select(I => ((Int32)(Ground.Y[I] / Machine.Blade) * _Width) + (Int32)(Ground.X[I] / Machine.Blade))
                .ToArray();
            _LeastPoints = ENOUGH * (Machine.Blade / Ground.Spacing) * (Machine.Blade / Ground.Spacing);
            Int32 Size = _Width * _Height;
            _Highest = new Double[Size];
            _Lowest = new Double[Size];
            _High = new Double[Size];
            _Low = new Double[Size];
            _Start = new Int32[Size + 1];
            HashSet<Int32>[] Over = new HashSet<Int32>[Size];
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                _Start[_Block[I] + 1] += 1;
                Lanes.AddLanesOver(I, Over[_Block[I]] ??= new HashSet<Int32>());
            }

            _LanesOver = Over.Select(O => (O == null) ? Array.Empty<Int32>() : O.ToArray()).ToArray();
            for (Int32 K = 0; K < Size; K += 1)
            {
                _Start[K + 1] += _Start[K];
            }

            Int32[] Next = (Int32[])_Start.Clone();
            _Point = new Int32[Ground.Count];
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                _Point[Next[_Block[I]]++] = I;
            }
        }

        /// <summary>True when there is a limit.</summary>
        public Boolean Limits { get; }

        /// <summary>Gets or sets a value indicating whether the limit is lifted for now.</summary>
        public Boolean Eased { get; set; }

        /// <summary>
        /// Measures how high and how low the ground is round every blade-wide block of the field. Only blocks where the
        /// ground has changed are measured again, and the lanes that this makes a difference to are marked stale.
        /// </summary>
        public void Look()
        {
            if (!Limits)
            {
                _Ground.Touched.Clear();
                return;
            }

            if (_Ground.AllTouched)
            {
                Parallel.For(0, _High.Length, Average);
                Parallel.For(0, _High.Length, K => Round(K));
                Array.Fill(_Lanes.Stale, true);
                _Ground.AllTouched = false;
                _Ground.Touched.Clear();
                return;
            }

            HashSet<Int32> Blocks = new HashSet<Int32>();
            foreach (Int32 I in _Ground.Touched)
            {
                Blocks.Add(_Block[I]);
            }

            _Ground.Touched.Clear();
            HashSet<Int32> Near = new HashSet<Int32>();
            foreach (Int32 K in Blocks)
            {
                Average(K);
                Int32 Row = K / _Width;
                Int32 Column = K % _Width;
                for (Int32 Y = Math.Max(0, Row - 1); Y <= Math.Min(_Height - 1, Row + 1); Y += 1)
                {
                    for (Int32 X = Math.Max(0, Column - 1); X <= Math.Min(_Width - 1, Column + 1); X += 1)
                    {
                        Near.Add((Y * _Width) + X);
                    }
                }
            }

            foreach (Int32 K in Near)
            {
                if (Round(K))
                {
                    foreach (Int32 Lane in _LanesOver[K])
                    {
                        _Lanes.Stale[Lane] = true;
                    }
                }
            }
        }

        /// <summary>Averages the height of one block, over the points the machine can reach.</summary>
        private void Average(Int32 K)
        {
            Double High = 0.0;
            Double Low = 0.0;
            Int32 Highs = 0;
            Int32 Lows = 0;
            for (Int32 N = _Start[K]; N < _Start[K + 1]; N += 1)
            {
                Int32 I = _Point[N];
                if (!_Lanes.Reachable[I])
                {
                    continue;
                }

                Int32 Surface = _Ground.Surface[I];
                if (Surface == Ground.FIELD)
                {
                    Low += _Ground.AboveField(I);
                    Lows += 1;
                }

                // A road that is already built never comes down, so it does not hold up the field beside it.
                if ((Surface == Ground.FIELD) || ((Surface > Ground.FIELD) && (_Ground.Delta[I] > 0.0)))
                {
                    High += _Ground.AboveField(I);
                    Highs += 1;
                }
            }

            Double Least = Math.Max(1.0, _LeastPoints);
            _High[K] = (Highs >= Least) ? High / Highs : Double.NaN;
            _Low[K] = (Lows >= Least) ? Low / Lows : Double.NaN;
        }

        /// <summary>Finds the highest and lowest of a block and the eight round it. True when either has changed.</summary>
        private Boolean Round(Int32 At)
        {
            Int32 Row = At / _Width;
            Int32 Column = At % _Width;
            Double Highest = Double.MinValue;
            Double Lowest = Double.MaxValue;
            for (Int32 Y = Math.Max(0, Row - 1); Y <= Math.Min(_Height - 1, Row + 1); Y += 1)
            {
                for (Int32 X = Math.Max(0, Column - 1); X <= Math.Min(_Width - 1, Column + 1); X += 1)
                {
                    Int32 K = (Y * _Width) + X;
                    Highest = Double.IsNaN(_High[K]) ? Highest : Math.Max(Highest, _High[K]);
                    Lowest = Double.IsNaN(_Low[K]) ? Lowest : Math.Min(Lowest, _Low[K]);
                }
            }

            Boolean Changed = (Highest != _Highest[At]) || (Lowest != _Lowest[At]);
            _Highest[At] = Highest;
            _Lowest[At] = Lowest;
            return Changed;
        }

        /// <summary>True when one more pass at a station would leave it too far below or above the ground round it.</summary>
        public Boolean TooFar(Int32 Station, Boolean Cutting)
        {
            if (!Limits || Eased || (!Cutting && _Lanes.Raised(Station)))
            {
                return false;
            }

            ReadOnlySpan<Int32> Points = _Lanes.PointsAt(Station);
            if (Points.Length == 0)
            {
                return false;
            }

            Double Level = 0.0;
            foreach (Int32 I in Points)
            {
                Level += _Ground.AboveField(I);
            }

            Level /= Points.Length;
            Int32 Block = _Block[Points[Points.Length / 2]];
            return Cutting ? (_Highest[Block] - Level > _MostBefore) : (Level - _Lowest[Block] > _MostBefore);
        }
    }
}

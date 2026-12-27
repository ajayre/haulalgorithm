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
        private readonly Double[] _Highest;
        private readonly Double[] _Lowest;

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
            _Highest = new Double[_Width * _Height];
            _Lowest = new Double[_Width * _Height];
        }

        /// <summary>True when there is a limit.</summary>
        public Boolean Limits { get; }

        /// <summary>Gets or sets a value indicating whether the limit is lifted for now.</summary>
        public Boolean Eased { get; set; }

        /// <summary>Measures how high and how low the ground is round every blade-wide block of the field.</summary>
        public void Look()
        {
            if (!Limits)
            {
                return;
            }

            // A road that is already built never comes down, so it does not hold up the field beside it.
            (Double[] High, Double[] Low) = (
                Heights(I => (_Ground.Surface[I] == Ground.FIELD) || ((_Ground.Surface[I] > Ground.FIELD) && (_Ground.Delta[I] > 0.0))),
                Heights(I => _Ground.Surface[I] == Ground.FIELD));

            Parallel.For(0, _Height, Row =>
            {
                for (Int32 Column = 0; Column < _Width; Column += 1)
                {
                    Double Highest = Double.MinValue;
                    Double Lowest = Double.MaxValue;
                    for (Int32 Y = Math.Max(0, Row - 1); Y <= Math.Min(_Height - 1, Row + 1); Y += 1)
                    {
                        for (Int32 X = Math.Max(0, Column - 1); X <= Math.Min(_Width - 1, Column + 1); X += 1)
                        {
                            Int32 K = (Y * _Width) + X;
                            Highest = Double.IsNaN(High[K]) ? Highest : Math.Max(Highest, High[K]);
                            Lowest = Double.IsNaN(Low[K]) ? Lowest : Math.Min(Lowest, Low[K]);
                        }
                    }

                    _Highest[(Row * _Width) + Column] = Highest;
                    _Lowest[(Row * _Width) + Column] = Lowest;
                }
            });
        }

        /// <summary>Average height of every block, counting the points asked for that the machine can reach. Not a number where there are too few.</summary>
        private Double[] Heights(Func<Int32, Boolean> Counts)
        {
            Double[] Sum = new Double[_Width * _Height];
            Int32[] Points = new Int32[_Width * _Height];
            for (Int32 I = 0; I < _Ground.Count; I += 1)
            {
                if (_Lanes.Reachable[I] && Counts(I))
                {
                    Sum[_Block[I]] += _Ground.AboveField(I);
                    Points[_Block[I]] += 1;
                }
            }

            for (Int32 K = 0; K < Sum.Length; K += 1)
            {
                Sum[K] = (Points[K] >= Math.Max(1.0, _LeastPoints)) ? Sum[K] / Points[K] : Double.NaN;
            }

            return Sum;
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

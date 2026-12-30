namespace HaulBuilder
{
    /// <summary>
    /// The field as surveyed points. Each point remembers how far it still sits above or below its design.
    /// Nothing is averaged into cells, so a pass changes exactly the ground the blade covers.
    /// </summary>
    internal sealed class Ground
    {
        /// <summary>Surface number of open field. Roads and pads are numbered from 1.</summary>
        public const Int32 FIELD = 0;

        /// <summary>A survey coarser than this is filled in, so several points always lie across the blade.</summary>
        private const Double COARSEST_SPACING_M = 0.9;

        private Ground(Double[] X, Double[] Y, Double[] Delta, Double[] Surveyed, Double Spacing, Double OriginX, Double OriginY)
        {
            this.X = X;
            this.Y = Y;
            this.Delta = Delta;
            this.Surveyed = Surveyed;
            this.Spacing = Spacing;
            this.OriginX = OriginX;
            this.OriginY = OriginY;
            Surface = new Int32[X.Length];
            KeptOut = new Boolean[X.Length];
            LeftLow = new Double[X.Length];
        }

        public Int32 Count
        {
            get { return X.Length; }
        }

        /// <summary>East of <see cref="OriginX"/>, in metres.</summary>
        public Double[] X { get; }

        /// <summary>North of <see cref="OriginY"/>, in metres.</summary>
        public Double[] Y { get; }

        /// <summary>Ground minus design. Positive is still to cut, negative is still to fill.</summary>
        public Double[] Delta { get; }

        /// <summary>Which surface each point belongs to.</summary>
        public Int32[] Surface { get; }

        /// <summary>Points inside a keep-out area. They are left as they are, so they are no part of the job.</summary>
        public Boolean[] KeptOut { get; }

        /// <summary>
        /// How far below the design each point is meant to end up, in metres, because the field is short of dirt.
        /// While it is set, <see cref="Delta"/> is measured from that lower height.
        /// </summary>
        public Double[] LeftLow { get; }

        /// <summary>Surveyed height of each point, in metres. It never changes.</summary>
        public Double[] Surveyed { get; }

        /// <summary>Points changed since the step limit last looked.</summary>
        public List<Int32> Touched { get; } = new List<Int32>();

        /// <summary>Gets or sets a value indicating whether any of the ground may have changed. Set it after replacing the heights.</summary>
        public Boolean AllTouched { get; set; } = true;

        /// <summary>Gets or sets how far each surface is built above the field, in metres, by surface number.</summary>
        public Double[] Rise { get; set; } = new Double[1];

        /// <summary>Height of a point above the finished field beside it. On a road or pad that is not its own design.</summary>
        public Double AboveField(Int32 Point)
        {
            return Delta[Point] + Rise[Math.Max(FIELD, Surface[Point])];
        }

        public Double Spacing { get; }

        public Double OriginX { get; }

        public Double OriginY { get; }

        /// <summary>Cubic yards under one point for each metre of height.</summary>
        public Double YardsPerMetre
        {
            get { return Spacing * Spacing * Constants.M3_TO_CY; }
        }

        public Double Acres
        {
            get { return Count * Spacing * Spacing / Constants.M2_PER_ACRE; }
        }

        /// <summary>Area that is part of the job: the field without its keep-out areas.</summary>
        public Double WorkAcres
        {
            get { return KeptOut.Count(K => !K) * Spacing * Spacing / Constants.M2_PER_ACRE; }
        }

        /// <summary>
        /// Takes the ground inside the keep-out areas out of the job. Its dirt is neither cut nor filled, so it must not
        /// be counted on to supply a road, or be matched to a fill somewhere else.
        /// </summary>
        /// <param name="Rings">Keep-out areas in project metres.</param>
        public void KeepOut(IEnumerable<List<(Double X, Double Y)>> Rings)
        {
            foreach (List<(Double X, Double Y)> Ring in Rings)
            {
                List<(Double X, Double Y)> Here = Ring.Select(P => (P.X - OriginX, P.Y - OriginY)).ToList();
                for (Int32 I = 0; I < Count; I += 1)
                {
                    if (!KeptOut[I] && (Geometry.DistanceOutside(X[I], Y[I], Here) <= 0.0))
                    {
                        KeptOut[I] = true;
                        Surface[I] = RoadPads.HAND;
                        Delta[I] = 0.0;
                    }
                }
            }
        }

        /// <summary>
        /// Leaves the fills of the open field low by one even depth, so that they need no more dirt than there is.
        /// Without this the hauls would finish some of the low ground and leave the rest in holes and mounds.
        /// Roads and pads are still built to their full height.
        /// </summary>
        /// <param name="SupplyBcy">Bank yards there are to fill with.</param>
        /// <param name="Shrink">Bank yards of cut for a yard of fill.</param>
        /// <param name="Only">Points the machine can work.</param>
        /// <returns>The depth in metres.</returns>
        public Double LeaveLow(Double SupplyBcy, Double Shrink, Boolean[] Only)
        {
            Double Need(Double Low)
            {
                Double Sum = 0.0;
                for (Int32 I = 0; I < Count; I += 1)
                {
                    if (Only[I])
                    {
                        Sum += Math.Max(0.0, -Delta[I] - ((Surface[I] == FIELD) ? Low : 0.0));
                    }
                }

                return Sum * YardsPerMetre * Shrink;
            }

            Double Least = 0.0;
            Double Most = Math.Max(0.0, -Delta.Min());
            for (Int32 Step = 0; Step < 50; Step += 1)
            {
                Double Middle = (Least + Most) * Constants.HALF_SCALE;
                if (Need(Middle) > SupplyBcy)
                {
                    Least = Middle;
                }
                else
                {
                    Most = Middle;
                }
            }

            for (Int32 I = 0; I < Count; I += 1)
            {
                if ((Surface[I] == FIELD) && (Delta[I] < 0.0))
                {
                    LeftLow[I] = Math.Min(Most, -Delta[I]);
                    Delta[I] += LeftLow[I];
                }
            }

            return Most;
        }

        /// <summary>Measures <see cref="Delta"/> from the design again.</summary>
        public void MeasureFromDesign()
        {
            for (Int32 I = 0; I < Count; I += 1)
            {
                Delta[I] -= LeftLow[I];
                LeftLow[I] = 0.0;
            }
        }

        /// <summary>Lays out places without heights, to find where the machine can work.</summary>
        /// <param name="Places">Places in project metres.</param>
        /// <returns>The ground, at its design everywhere.</returns>
        public static Ground FromPlaces(IReadOnlyList<(Double X, Double Y)> Places)
        {
            return FromField(new AgdField(
                Places.Select(P => new AgdPoint(0.0, 0.0, 0.0, 0.0, false, P.X, P.Y)).ToList(), new List<AgdPoint>(), 0, true, 0.0, 0.0, 0));
        }

        public static Ground FromField(AgdField Field)
        {
            List<AgdPoint> Points = Field.Points.Where(P => !P.IsBoundary).ToList();
            if (Points.Count < 10)
            {
                throw new InvalidDataException("The survey has too few points to plan.");
            }

            Double MinX = Points.Min(P => P.Easting);
            Double MinY = Points.Min(P => P.Northing);
            Double[] X = Points.Select(P => P.Easting - MinX).ToArray();
            Double[] Y = Points.Select(P => P.Northing - MinY).ToArray();
            Double[] Delta = Points.Select(P => P.Existing - P.Proposed).ToArray();
            Double[] Surveyed = Points.Select(P => P.Existing).ToArray();
            Double Spacing = MedianSpacing(X, Y);
            if (Spacing > COARSEST_SPACING_M)
            {
                (X, Y, Delta, Surveyed, Spacing) = FillIn(X, Y, Delta, Surveyed, Spacing);
            }

            return new Ground(X, Y, Delta, Surveyed, Spacing, MinX, MinY);
        }

        /// <summary>Bank yards above the design by more than the tolerance, over every point or only the ones marked.</summary>
        public Double CutLeft(Double Tolerance, Boolean[]? Only = null)
        {
            Double Sum = 0.0;
            for (Int32 I = 0; I < Count; I += 1)
            {
                if ((Delta[I] > Tolerance) && ((Only == null) || Only[I]))
                {
                    Sum += Delta[I];
                }
            }

            return Sum * YardsPerMetre;
        }

        /// <summary>Bank yards needed to raise everything below the design by more than the tolerance.</summary>
        public Double FillLeft(Double Tolerance, Double Shrink, Boolean[]? Only = null)
        {
            Double Sum = 0.0;
            for (Int32 I = 0; I < Count; I += 1)
            {
                if ((Delta[I] < -Tolerance) && ((Only == null) || Only[I]))
                {
                    Sum -= Delta[I];
                }
            }

            return Sum * YardsPerMetre * Shrink;
        }

        private static Double MedianSpacing(Double[] X, Double[] Y)
        {
            Double Area = Math.Max(1.0, (X.Max() + 1.0) * (Y.Max() + 1.0));
            PointIndex Index = new PointIndex(X, Y, Math.Max(1.0, 2.0 * Math.Sqrt(Area / X.Length)));
            Int32 Step = Math.Max(1, X.Length / 2000);
            List<Double> Nearest = new List<Double>();
            for (Int32 I = 0; I < X.Length; I += Step)
            {
                (_, Double Distance) = Index.Nearest(X[I], Y[I], I);
                Nearest.Add(Distance);
            }

            Nearest.Sort();
            return Nearest[Nearest.Count / 2];
        }

        /// <summary>Puts a fine even grid over a coarse survey, weighting the nearest points by distance.</summary>
        private static (Double[] X, Double[] Y, Double[] Delta, Double[] Surveyed, Double Spacing) FillIn(Double[] X, Double[] Y, Double[] Delta, Double[] Surveyed, Double Spacing)
        {
            Double Fine = Spacing / Math.Ceiling(Spacing / 0.65);
            PointIndex Index = new PointIndex(X, Y, Spacing * 1.5);
            List<Double> Nx = new List<Double>();
            List<Double> Ny = new List<Double>();
            List<Double> Nd = new List<Double>();
            List<Double> Nh = new List<Double>();
            for (Double Py = 0.0; Py <= Y.Max(); Py += Fine)
            {
                for (Double Px = 0.0; Px <= X.Max(); Px += Fine)
                {
                    Double Sum = 0.0;
                    Double Height = 0.0;
                    Double Weight = 0.0;
                    Double Closest = Double.MaxValue;
                    foreach (Int32 I in Index.Around(Px, Py, Spacing * 1.5))
                    {
                        Double Square = ((X[I] - Px) * (X[I] - Px)) + ((Y[I] - Py) * (Y[I] - Py));
                        Closest = Math.Min(Closest, Square);
                        Double W = 1.0 / (Square + 1e-3);
                        Sum += W * Delta[I];
                        Height += W * Surveyed[I];
                        Weight += W;
                    }

                    if (Closest <= Spacing * Spacing * 0.55)
                    {
                        Nx.Add(Px);
                        Ny.Add(Py);
                        Nd.Add(Sum / Weight);
                        Nh.Add(Height / Weight);
                    }
                }
            }

            return (Nx.ToArray(), Ny.ToArray(), Nd.ToArray(), Nh.ToArray(), Fine);
        }
    }

    /// <summary>Finds survey points near a place.</summary>
    internal sealed class PointIndex
    {
        private readonly Double[] _X;
        private readonly Double[] _Y;
        private readonly Double _Size;
        private readonly Int32 _Width;
        private readonly Int32 _Height;
        private readonly Int32[] _Start;
        private readonly Int32[] _Item;

        public PointIndex(Double[] X, Double[] Y, Double Size)
        {
            _X = X;
            _Y = Y;
            _Size = Size;
            _Width = (Int32)(X.Max() / Size) + 1;
            _Height = (Int32)(Y.Max() / Size) + 1;
            _Start = new Int32[(_Width * _Height) + 1];
            Int32[] Bin = new Int32[X.Length];
            for (Int32 I = 0; I < X.Length; I += 1)
            {
                Bin[I] = (Math.Max(0, (Int32)(Y[I] / Size)) * _Width) + Math.Max(0, (Int32)(X[I] / Size));
                _Start[Bin[I] + 1] += 1;
            }

            for (Int32 B = 0; B < _Width * _Height; B += 1)
            {
                _Start[B + 1] += _Start[B];
            }

            _Item = new Int32[X.Length];
            Int32[] Next = (Int32[])_Start.Clone();
            for (Int32 I = 0; I < X.Length; I += 1)
            {
                _Item[Next[Bin[I]]++] = I;
            }
        }

        /// <summary>Points in the square of half-side <paramref name="Reach"/> around a place.</summary>
        public IEnumerable<Int32> Around(Double Px, Double Py, Double Reach)
        {
            Int32 X0 = Math.Max(0, (Int32)Math.Floor((Px - Reach) / _Size));
            Int32 X1 = Math.Min(_Width - 1, (Int32)Math.Floor((Px + Reach) / _Size));
            Int32 Y0 = Math.Max(0, (Int32)Math.Floor((Py - Reach) / _Size));
            Int32 Y1 = Math.Min(_Height - 1, (Int32)Math.Floor((Py + Reach) / _Size));
            for (Int32 By = Y0; By <= Y1; By += 1)
            {
                for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                {
                    Int32 Bin = (By * _Width) + Bx;
                    for (Int32 K = _Start[Bin]; K < _Start[Bin + 1]; K += 1)
                    {
                        Int32 I = _Item[K];
                        if ((Math.Abs(_X[I] - Px) <= Reach) && (Math.Abs(_Y[I] - Py) <= Reach))
                        {
                            yield return I;
                        }
                    }
                }
            }
        }

        public (Int32 Point, Double Distance) Nearest(Double Px, Double Py, Int32 Skip = -1)
        {
            for (Double Reach = _Size; Reach < 1e6; Reach *= 2.0)
            {
                Int32 Best = -1;
                Double Square = Reach * Reach;
                foreach (Int32 I in Around(Px, Py, Reach))
                {
                    Double D = ((_X[I] - Px) * (_X[I] - Px)) + ((_Y[I] - Py) * (_Y[I] - Py));
                    if ((I != Skip) && (D < Square))
                    {
                        Square = D;
                        Best = I;
                    }
                }

                if (Best >= 0)
                {
                    return (Best, Math.Sqrt(Square));
                }
            }

            return (-1, Double.MaxValue);
        }
    }
}

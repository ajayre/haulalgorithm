using System.Numerics;

namespace HaulBuilder
{
    /// <summary>
    /// Works out where each yard of cut should go for the least total carrying distance over the whole field.
    /// The answer is kept as a worth for every place: hauls that follow the best overall plan score the same,
    /// and hauls that would strand dirt somewhere else score worse.
    /// </summary>
    internal sealed class DirtGuide
    {
        private const Double BLOCK = 15.0;
        private const Double NODE = 4.0;

        private readonly Int32 _Width;
        private readonly Int32 _Height;
        private readonly Single[] _Cut;
        private readonly Single[] _Fill;
        private readonly List<(Double FromX, Double FromY, Double ToX, Double ToY, Double Yards)> _Trips = new List<(Double FromX, Double FromY, Double ToX, Double ToY, Double Yards)>();

        /// <summary>
        /// Matches the cuts of a field to its fills.
        /// </summary>
        /// <param name="Ground">The field as it is now.</param>
        /// <param name="Matched">Told the share of the cuts matched so far, from 0 to 1. On a big field the matching takes a while.</param>
        /// <param name="Last">The matching before this one. Starting from it is much quicker, and comes to the same answer.</param>
        public DirtGuide(Ground Ground, Action<Double>? Matched = null, DirtGuide? Last = null)
        {
            Int32 Across = (Int32)(Ground.X.Max() / BLOCK) + 1;
            Int32 Up = (Int32)(Ground.Y.Max() / BLOCK) + 1;
            Double[] Net = new Double[Across * Up];
            Double Cut = 0.0;
            Double Fill = 0.0;
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                Cut += Math.Max(0.0, Ground.Delta[I]);
                Fill += Math.Max(0.0, -Ground.Delta[I]);
            }

            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                // Scale both sides to one so an unbalanced field still has an answer.
                Double Share = (Ground.Delta[I] > 0.0) ? Ground.Delta[I] / Cut : Ground.Delta[I] / Fill;
                Net[((Int32)(Ground.Y[I] / BLOCK) * Across) + (Int32)(Ground.X[I] / BLOCK)] += Share;
            }

            List<(Double X, Double Y, Double Mass)> From = new List<(Double X, Double Y, Double Mass)>();
            List<(Double X, Double Y, Double Mass)> To = new List<(Double X, Double Y, Double Mass)>();
            for (Int32 K = 0; K < Net.Length; K += 1)
            {
                (Double X, Double Y) At = (((K % Across) + 0.5) * BLOCK, ((K / Across) + 0.5) * BLOCK);
                if (Net[K] > 1e-9)
                {
                    From.Add((At.X, At.Y, Net[K]));
                }
                else if (Net[K] < -1e-9)
                {
                    To.Add((At.X, At.Y, -Net[K]));
                }
            }

            Double EndX = Ground.X.Max();
            Double EndY = Ground.Y.Max();
            _Width = (Int32)(EndX / NODE) + 2;
            _Height = (Int32)(EndY / NODE) + 2;
            _Cut = new Single[_Width * _Height];
            _Fill = new Single[_Width * _Height];
            if ((From.Count == 0) || (To.Count == 0))
            {
                return;
            }

            // The middle of a block at the edge can lie past the end of the field, where there are no worths.
            Double[]? Hint = (Last == null) ? null : To.Select(P => Last.Fill(Math.Min(P.X, EndX), Math.Min(P.Y, EndY))).ToArray();
            (Double[] U, Double[] V, Double Mean) = Match(From, To, (I, J, Mass) => _Trips.Add((From[I].X, From[I].Y, To[J].X, To[J].Y, Mass * Cut * Ground.YardsPerMetre)), Matched, Hint);
            AverageCarryM = Mean;
            Parallel.For(0, _Cut.Length, K =>
            {
                Double X = (K % _Width) * NODE;
                Double Y = (K / _Width) * NODE;
                Double Worth = Double.MaxValue;
                for (Int32 J = 0; J < To.Count; J += 1)
                {
                    Worth = Math.Min(Worth, Geometry.Distance(X, Y, To[J].X, To[J].Y) - V[J]);
                }

                _Cut[K] = (Single)Worth;
                Worth = Double.MaxValue;
                for (Int32 I = 0; I < From.Count; I += 1)
                {
                    Worth = Math.Min(Worth, Geometry.Distance(X, Y, From[I].X, From[I].Y) - U[I]);
                }

                _Fill[K] = (Single)Worth;
            });
        }

        /// <summary>Metres the average yard would be carried in the best possible plan.</summary>
        public Double AverageCarryM { get; }

        /// <summary>Where the best possible plan carries dirt from and to, and how many yards.</summary>
        public IReadOnlyList<(Double FromX, Double FromY, Double ToX, Double ToY, Double Yards)> Trips
        {
            get { return _Trips; }
        }

        /// <summary>Worth of digging here, in metres of carrying.</summary>
        public Double Cut(Double X, Double Y)
        {
            return _Cut[((Int32)((Y / NODE) + 0.5) * _Width) + (Int32)((X / NODE) + 0.5)];
        }

        /// <summary>Worth of dumping here, in metres of carrying.</summary>
        public Double Fill(Double X, Double Y)
        {
            return _Fill[((Int32)((Y / NODE) + 0.5) * _Width) + (Int32)((X / NODE) + 0.5)];
        }

        /// <summary>Reaches every fill from one cut, several at a time. Returns the nearest fill still open.</summary>
        private static Double Relax(Span<Double> Cost, Double[] V, Double[] Reach, Double[] Open, Double[] Via, Double U, Double Nearest, Int32 At)
        {
            Int32 Wide = Vector<Double>.Count;
            Vector<Double> Us = new(U);
            Vector<Double> Base = new(Nearest);
            Vector<Double> From = new((Double)At);
            Vector<Double> Low = new(Double.MaxValue);
            Int32 J = 0;
            for (; J <= V.Length - Wide; J += Wide)
            {
                Vector<Double> Next = Base + Vector.Max(Vector<Double>.Zero, new Vector<Double>(Cost.Slice(J)) - Us - new Vector<Double>(V, J));
                Vector<Double> Was = new(Reach, J);
                Vector<Double> Still = new(Open, J);
                Vector<Int64> Better = Vector.LessThan(Next, Was);
                if (Vector.LessThanAny(Next, Was))
                {
                    Vector.ConditionalSelect(Better, Next, Was).CopyTo(Reach, J);
                    Still = Vector.ConditionalSelect(Better, Next, Still);
                    Still.CopyTo(Open, J);
                    Vector.ConditionalSelect(Better, From, new Vector<Double>(Via, J)).CopyTo(Via, J);
                }

                Low = Vector.Min(Low, Still);
            }

            Double Least = Double.MaxValue;
            for (Int32 K = 0; K < Wide; K += 1)
            {
                Least = Math.Min(Least, Low[K]);
            }

            for (; J < V.Length; J += 1)
            {
                Double Next = Nearest + Math.Max(0.0, Cost[J] - U - V[J]);
                if (Next < Reach[J])
                {
                    Reach[J] = Next;
                    Open[J] = Next;
                    Via[J] = At;
                }

                Least = Math.Min(Least, Open[J]);
            }

            return Least;
        }

        /// <summary>The smallest of many numbers, several at a time.</summary>
        private static Double Least(Double[] Values)
        {
            Int32 Wide = Vector<Double>.Count;
            Vector<Double> Low = new(Double.MaxValue);
            Int32 J = 0;
            for (; J <= Values.Length - Wide; J += Wide)
            {
                Low = Vector.Min(Low, new Vector<Double>(Values, J));
            }

            Double Best = Double.MaxValue;
            for (Int32 K = 0; K < Wide; K += 1)
            {
                Best = Math.Min(Best, Low[K]);
            }

            for (; J < Values.Length; J += 1)
            {
                Best = Math.Min(Best, Values[J]);
            }

            return Best;
        }

        /// <summary>
        /// Exact least-carry matching by shortest augmenting paths.
        /// Returns worths U and V with U[i] + V[j] never above the distance from i to j.
        /// <paramref name="Hint"/> is a guess at V. A good one saves most of the work. A bad one does no harm.
        /// </summary>
        internal static (Double[] U, Double[] V, Double Mean) Match(
            List<(Double X, Double Y, Double Mass)> From,
            List<(Double X, Double Y, Double Mass)> To,
            Action<Int32, Int32, Double>? Each = null,
            Action<Double>? Matched = null,
            Double[]? Hint = null)
        {
            Int32 N = From.Count;
            Int32 M = To.Count;
            Double[] Flow = new Double[M * N];
            Boolean[] Listed = new Boolean[M * N];
            List<Int32>[] Users = Enumerable.Range(0, M).Select(_ => new List<Int32>()).ToArray();
            Double[] Supply = From.Select(P => P.Mass).ToArray();
            Double[] Demand = To.Select(P => P.Mass).ToArray();

            // Both sides must total the same. Rounding is spread over the demand.
            Double Scale = Supply.Sum() / Demand.Sum();
            Double Whole = Supply.Sum();
            for (Int32 J = 0; J < M; J += 1)
            {
                Demand[J] *= Scale;
            }

            Double[] Cost = new Double[N * M];
            for (Int32 I = 0; I < N; I += 1)
            {
                for (Int32 J = 0; J < M; J += 1)
                {
                    Cost[(I * M) + J] = Geometry.Distance(From[I].X, From[I].Y, To[J].X, To[J].Y);
                }
            }

            Double Small = Whole * 1e-10;
            Double[] U = new Double[N];
            Double[] V = new Double[M];
            for (Int32 J = 0; J < M; J += 1)
            {
                V[J] = Double.MaxValue;
                for (Int32 I = 0; I < N; I += 1)
                {
                    V[J] = Math.Min(V[J], Cost[(I * M) + J]);
                }
            }

            if (Hint != null)
            {
                // Any V will do to start from, as long as every U is brought down to suit it.
                V = (Double[])Hint.Clone();
                for (Int32 I = 0; I < N; I += 1)
                {
                    U[I] = Double.MaxValue;
                    for (Int32 J = 0; J < M; J += 1)
                    {
                        U[I] = Math.Min(U[I], Cost[(I * M) + J] - V[J]);
                    }
                }
            }

            Double[] ReachI = new Double[N];
            Int32[] ViaI = new Int32[N];
            Double[] ReachJ = new Double[M];
            Double[] OpenJ = new Double[M];
            Double[] ViaJ = new Double[M];
            List<Int32> OpenI = new List<Int32>();
            List<Int32> DoneI = new List<Int32>();
            List<Int32> DoneJ = new List<Int32>();
            for (Int32 Source = 0; Source < N; Source += 1)
            {
                Matched?.Invoke(Source / (Double)N);
                while (Supply[Source] > Small)
                {
                    Array.Fill(ReachI, Double.MaxValue);
                    Array.Fill(ReachJ, Double.MaxValue);
                    Array.Fill(OpenJ, Double.MaxValue);
                    OpenI.Clear();
                    DoneI.Clear();
                    DoneJ.Clear();
                    ReachI[Source] = 0.0;
                    OpenI.Add(Source);
                    Double NearJ = Double.MaxValue;
                    Int32 End = -1;
                    while (true)
                    {
                        // Only a few cuts are ever open at once, so those are kept in a list.
                        Int32 Slot = -1;
                        Double Nearest = Double.MaxValue;
                        for (Int32 K = 0; K < OpenI.Count; K += 1)
                        {
                            Double R = ReachI[OpenI[K]];
                            if ((R < Nearest) || ((R == Nearest) && (Slot >= 0) && (OpenI[K] < OpenI[Slot])))
                            {
                                Nearest = R;
                                Slot = K;
                            }
                        }

                        if ((Slot < 0) && (NearJ == Double.MaxValue))
                        {
                            break;
                        }

                        if ((Slot >= 0) && (Nearest <= NearJ))
                        {
                            Int32 At = OpenI[Slot];
                            OpenI[Slot] = OpenI[^1];
                            OpenI.RemoveAt(OpenI.Count - 1);
                            DoneI.Add(At);
                            NearJ = Relax(Cost.AsSpan(At * M, M), V, ReachJ, OpenJ, ViaJ, U[At], Nearest, At);
                            continue;
                        }

                        Nearest = NearJ;
                        Int32 J = Array.IndexOf(OpenJ, NearJ);
                        OpenJ[J] = Double.MaxValue;
                        DoneJ.Add(J);
                        if (Demand[J] > Small)
                        {
                            End = J;
                            break;
                        }

                        NearJ = Least(OpenJ);
                        foreach (Int32 I in Users[J])
                        {
                            if (Flow[(J * N) + I] > Small)
                            {
                                // A cut that is done was reached for no more than this, so it is never opened again.
                                Double Next = Nearest + Math.Max(0.0, U[I] + V[J] - Cost[(I * M) + J]);
                                if (Next < ReachI[I])
                                {
                                    if (ReachI[I] == Double.MaxValue)
                                    {
                                        OpenI.Add(I);
                                    }

                                    ReachI[I] = Next;
                                    ViaI[I] = J;
                                }
                            }
                        }
                    }

                    if (End < 0)
                    {
                        break;
                    }

                    Double Total = ReachJ[End];
                    foreach (Int32 I in DoneI)
                    {
                        if (ReachI[I] < Total)
                        {
                            U[I] += Total - ReachI[I];
                        }
                    }

                    foreach (Int32 J in DoneJ)
                    {
                        if (ReachJ[J] < Total)
                        {
                            V[J] -= Total - ReachJ[J];
                        }
                    }

                    Double Move = Math.Min(Supply[Source], Demand[End]);
                    for (Int32 J = End, I = (Int32)ViaJ[End]; I != Source; J = ViaI[I], I = (Int32)ViaJ[J])
                    {
                        Move = Math.Min(Move, Flow[(ViaI[I] * N) + I]);
                    }

                    for (Int32 J = End; ;)
                    {
                        Int32 I = (Int32)ViaJ[J];
                        Int32 Into = (J * N) + I;
                        Flow[Into] += Move;
                        if (!Listed[Into])
                        {
                            Listed[Into] = true;
                            Users[J].Add(I);
                        }

                        if (I == Source)
                        {
                            break;
                        }

                        J = ViaI[I];
                        Flow[(J * N) + I] -= Move;
                    }

                    Supply[Source] -= Move;
                    Demand[End] -= Move;
                }
            }

            if (Hint != null)
            {
                // All of U can go up and all of V down by the same amount and still fit, but the planner compares single
                // cuts by their worth, so the level matters. Starting from nothing, some fill always keeps the distance to
                // its nearest cut as its worth. Bring the worths back to that level.
                Double Shift = Double.MaxValue;
                for (Int32 J = 0; J < M; J += 1)
                {
                    Double Near = Double.MaxValue;
                    for (Int32 I = 0; I < N; I += 1)
                    {
                        Near = Math.Min(Near, Cost[(I * M) + J]);
                    }

                    Shift = Math.Min(Shift, Near - V[J]);
                }

                for (Int32 J = 0; J < M; J += 1)
                {
                    V[J] += Shift;
                }

                for (Int32 I = 0; I < N; I += 1)
                {
                    U[I] -= Shift;
                }
            }

            Double Sum = 0.0;
            for (Int32 I = 0; I < N; I += 1)
            {
                for (Int32 J = 0; J < M; J += 1)
                {
                    Double Here = Flow[(J * N) + I];
                    Sum += Here * Cost[(I * M) + J];
                    if (Here > Small)
                    {
                        Each?.Invoke(I, J, Here);
                    }
                }
            }

            return (U, V, Sum / Whole);
        }
    }
}

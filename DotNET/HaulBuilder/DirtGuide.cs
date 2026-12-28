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
        /// <param name="Matched">Told the share of the cuts matched so far, from 0 to 1. On a big field the matching takes seconds.</param>
        public DirtGuide(Ground Ground, Action<Double>? Matched = null)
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

            _Width = (Int32)(Ground.X.Max() / NODE) + 2;
            _Height = (Int32)(Ground.Y.Max() / NODE) + 2;
            _Cut = new Single[_Width * _Height];
            _Fill = new Single[_Width * _Height];
            if ((From.Count == 0) || (To.Count == 0))
            {
                return;
            }

            (Double[] U, Double[] V, Double Mean) = Match(From, To, (I, J, Mass) => _Trips.Add((From[I].X, From[I].Y, To[J].X, To[J].Y, Mass * Cut * Ground.YardsPerMetre)), Matched);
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

        /// <summary>
        /// Exact least-carry matching by shortest augmenting paths.
        /// Returns worths U and V with U[i] + V[j] never above the distance from i to j.
        /// </summary>
        internal static (Double[] U, Double[] V, Double Mean) Match(
            List<(Double X, Double Y, Double Mass)> From,
            List<(Double X, Double Y, Double Mass)> To,
            Action<Int32, Int32, Double>? Each = null,
            Action<Double>? Matched = null)
        {
            Int32 N = From.Count;
            Int32 M = To.Count;
            Double[,] Flow = new Double[N, M];
            Double[] Supply = From.Select(P => P.Mass).ToArray();
            Double[] Demand = To.Select(P => P.Mass).ToArray();

            // Both sides must total the same. Rounding is spread over the demand.
            Double Scale = Supply.Sum() / Demand.Sum();
            Double Whole = Supply.Sum();
            for (Int32 J = 0; J < M; J += 1)
            {
                Demand[J] *= Scale;
            }

            Double[,] Cost = new Double[N, M];
            for (Int32 I = 0; I < N; I += 1)
            {
                for (Int32 J = 0; J < M; J += 1)
                {
                    Cost[I, J] = Geometry.Distance(From[I].X, From[I].Y, To[J].X, To[J].Y);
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
                    V[J] = Math.Min(V[J], Cost[I, J]);
                }
            }

            Double[] Reach = new Double[N + M];
            Int32[] Via = new Int32[N + M];
            Boolean[] Done = new Boolean[N + M];
            for (Int32 Source = 0; Source < N; Source += 1)
            {
                Matched?.Invoke(Source / (Double)N);
                while (Supply[Source] > Small)
                {
                    Array.Fill(Reach, Double.MaxValue);
                    Array.Fill(Via, -1);
                    Array.Clear(Done);
                    Reach[Source] = 0.0;
                    Int32 End = -1;
                    while (true)
                    {
                        Int32 At = -1;
                        Double Nearest = Double.MaxValue;
                        for (Int32 K = 0; K < N + M; K += 1)
                        {
                            if (!Done[K] && (Reach[K] < Nearest))
                            {
                                Nearest = Reach[K];
                                At = K;
                            }
                        }

                        if (At < 0)
                        {
                            break;
                        }

                        Done[At] = true;
                        if (At >= N)
                        {
                            Int32 J = At - N;
                            if (Demand[J] > Small)
                            {
                                End = At;
                                break;
                            }

                            for (Int32 I = 0; I < N; I += 1)
                            {
                                if (!Done[I] && (Flow[I, J] > Small))
                                {
                                    Double Next = Nearest + Math.Max(0.0, U[I] + V[J] - Cost[I, J]);
                                    if (Next < Reach[I])
                                    {
                                        Reach[I] = Next;
                                        Via[I] = At;
                                    }
                                }
                            }
                        }
                        else
                        {
                            for (Int32 J = 0; J < M; J += 1)
                            {
                                if (!Done[N + J])
                                {
                                    Double Next = Nearest + Math.Max(0.0, Cost[At, J] - U[At] - V[J]);
                                    if (Next < Reach[N + J])
                                    {
                                        Reach[N + J] = Next;
                                        Via[N + J] = At;
                                    }
                                }
                            }
                        }
                    }

                    if (End < 0)
                    {
                        break;
                    }

                    Double Total = Reach[End];
                    for (Int32 K = 0; K < N + M; K += 1)
                    {
                        if (Done[K] && (Reach[K] < Total))
                        {
                            if (K < N)
                            {
                                U[K] += Total - Reach[K];
                            }
                            else
                            {
                                V[K - N] -= Total - Reach[K];
                            }
                        }
                    }

                    Double Move = Math.Min(Supply[Source], Demand[End - N]);
                    for (Int32 K = End; K != Source; K = Via[K])
                    {
                        if (K < N)
                        {
                            Move = Math.Min(Move, Flow[K, Via[K] - N]);
                        }
                    }

                    for (Int32 K = End; K != Source; K = Via[K])
                    {
                        if (K < N)
                        {
                            Flow[K, Via[K] - N] -= Move;
                        }
                        else
                        {
                            Flow[Via[K], K - N] += Move;
                        }
                    }

                    Supply[Source] -= Move;
                    Demand[End - N] -= Move;
                }
            }

            Double Sum = 0.0;
            for (Int32 I = 0; I < N; I += 1)
            {
                for (Int32 J = 0; J < M; J += 1)
                {
                    Sum += Flow[I, J] * Cost[I, J];
                    if (Flow[I, J] > Small)
                    {
                        Each?.Invoke(I, J, Flow[I, J]);
                    }
                }
            }

            return (U, V, Sum / Whole);
        }
    }
}

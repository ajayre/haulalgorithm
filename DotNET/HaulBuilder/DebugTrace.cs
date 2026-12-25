using System.Collections;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace HaulBuilder
{
    /// <summary>Why a trip the planner looked at came to nothing.</summary>
    internal enum Miss
    {
        /// <summary>The machine cannot drive from where it is to the start of the cut.</summary>
        NoWayToCut,

        /// <summary>No dump with room to turn could be reached from the cut.</summary>
        NoDump,

        /// <summary>The dumps had room for none of the load.</summary>
        NoRoomInDump,

        /// <summary>It cost more diesel than the dirt is worth moving for.</summary>
        NotWorthIt,

        /// <summary>The load was smaller than the smallest allowed.</summary>
        TooSmall,

        /// <summary>One of the drives that join the runs does not fit.</summary>
        CannotJoin,
    }

    /// <summary>
    /// Writes down what the planner does, for finding out why a plan came out the way it did.
    /// It only watches. The plan is the same with or without it.
    /// Every line goes to the file at once, so a run that hangs or fails still leaves its trace behind.
    /// </summary>
    internal sealed class DebugTrace : IDisposable
    {
        /// <summary>Faults of one kind written out in full. The totals are always given.</summary>
        private const Int32 MOST_FAULTS = 50;

        private static readonly String[] MissNames = { "no way to cut", "no dump", "no room in dump", "not worth it", "too small", "cannot join" };

        private readonly StreamWriter _File;
        private readonly Stopwatch _Clock = Stopwatch.StartNew();
        private readonly Int64[] _Missed = new Int64[MissNames.Length];
        private readonly Int64[] _MissedInAll = new Int64[MissNames.Length];
        private readonly Dictionary<String, Int32> _Faults = new Dictionary<String, Int32>();
        private Double _LastHaul;
        private Search _Search;

        /// <summary>Starts the file, replacing any that is there. Its folder is made if need be.</summary>
        public DebugTrace(String Path)
        {
            String Full = System.IO.Path.GetFullPath(Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Full)!);
            _File = new StreamWriter(Full, false, new UTF8Encoding(false)) { AutoFlush = true };
        }

        /// <summary>What one look for the next haul found. Money is in dollars of diesel.</summary>
        /// <param name="Cuts">Cuts that could be started.</param>
        /// <param name="Paying">Cuts that looked worth making, before a dump was found.</param>
        /// <param name="Dumps">Dumps that could be started.</param>
        /// <param name="Turnable">Dumps with room to turn round afterwards.</param>
        /// <param name="Trips">Whole trips built.</param>
        /// <param name="Score">Score of the trip chosen. The most negative wins.</param>
        /// <param name="Next">Score of the best trip not chosen. Zero when there was none.</param>
        /// <param name="DriveIn">Diesel to reach the cut, part of the score.</param>
        /// <param name="Wander">Charge for leaving the area being worked, part of the score.</param>
        public readonly record struct Search(Int32 Cuts, Int32 Paying, Int32 Dumps, Int32 Turnable, Int32 Trips, Double Score, Double Next, Double DriveIn, Double Wander);

        /// <summary>Writes one line, with the seconds since the start.</summary>
        public void Say(FormattableString Text)
        {
            _File.WriteLine(String.Format(CultureInfo.InvariantCulture, "[{0,8:F2} s] ", _Clock.Elapsed.TotalSeconds) + FormattableString.Invariant(Text));
        }

        public void Heading(String Title)
        {
            _File.WriteLine();
            _File.WriteLine("==== " + Title + " ====");
        }

        /// <summary>Writes which build is running and everything it was asked to do.</summary>
        public void Begin(HaulBuilderOptions Options)
        {
            _File.WriteLine("Haul Builder debug trace");
            Line(0, $"Started {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line(0, $"Engine {typeof(DebugTrace).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion}");
            Heading("Options");
            WriteObject(Options, 0);
        }

        /// <summary>Writes a fingerprint of the survey file, to tell whether two runs had the same input.</summary>
        public void Input(String Path)
        {
            using FileStream Stream = File.OpenRead(Path);
            Say($"Survey file {Stream.Length} bytes, SHA-256 {Convert.ToHexString(SHA256.HashData(Stream))}");
        }

        public void Machine(Machine Machine)
        {
            Heading("Machine");
            Line(0, $"Bowl {Machine.Bowl:F2} yd, blade {Machine.Blade:F3} m, lift {Machine.Lift * 1000.0:F0} mm, turning radius {Machine.Radius:F2} m, straight lead {Machine.Lead:F2} m");
            foreach ((String Name, Gait Gait) in new[]
            {
                ("cut", Machine.Cut), ("haul", Machine.Haul), ("haul, turning", Machine.HaulTurn), ("fill", Machine.Fill),
                ("grade", Machine.Grade), ("return", Machine.Return), ("return, turning", Machine.ReturnTurn),
            })
            {
                Line(0, $"{Name,-16} {Gait.Speed:F2} m/s, {Gait.GallonsPerSecond * Constants.SECONDS_PER_HOUR:F2} gal/h, ${Gait.CostPerMetre * 1000.0:F2} per km");
            }
        }

        /// <summary>Starts the list of hauls as they are chosen.</summary>
        public void Columns()
        {
            Line(0, $"Score, next, drive in and wander are dollars of diesel less what moving the dirt is worth. The lowest score wins.");
            Line(0, $"Runs are lane:first station>last station (yards). A station is {FieldLanes.STATION} m.");
            Line(0, $"{"haul",5} {"yd",6} {"load",5} {"score",9} {"next",9} {"drive in",8} {"wander",7} {"cuts",6} {"paying",6} {"dumps",6} {"turn ok",7} {"trips",5} {"left yd",9} {"ms",6}");
        }

        /// <summary>Clears the counts before the next haul is looked for.</summary>
        public void Look()
        {
            Array.Clear(_Missed);
            _Search = default;
            _LastHaul = _Clock.Elapsed.TotalMilliseconds;
        }

        public void Found(Search Search)
        {
            _Search = Search;
        }

        /// <summary>Counts a trip that came to nothing. Safe to call from any thread.</summary>
        public void Missed(Miss Why)
        {
            Interlocked.Increment(ref _Missed[(Int32)Why]);
            Interlocked.Increment(ref _MissedInAll[(Int32)Why]);
        }

        /// <summary>Writes the haul just chosen.</summary>
        public void Chose(Int32 Number, Haul Haul, Double Bowl, Double Left)
        {
            Line(0, $"{Number,5} {Haul.Yards,6:F2} {100.0 * Haul.Yards / Bowl,4:F0}% {_Search.Score,9:F3} {_Search.Next,9:F3} {_Search.DriveIn,8:F3} {_Search.Wander,7:F3} {_Search.Cuts,6} {_Search.Paying,6} {_Search.Dumps,6} {_Search.Turnable,7} {_Search.Trips,5} {Left,9:F1} {_Clock.Elapsed.TotalMilliseconds - _LastHaul,6:F0}  cut {Runs(Haul.Cuts)} dump {Runs(Haul.Fills)}{Misses(_Missed, "; missed: ")}");
        }

        /// <summary>Writes why there was no next haul.</summary>
        public void NoHaul(Double Left)
        {
            Say($"No haul worth making. {Left:F1} yd left. {_Search.Cuts} cuts, {_Search.Paying} looked worth making; {_Search.Dumps} dumps, {_Search.Turnable} with room to turn; {_Search.Trips} trips built{Misses(_Missed, "; missed: ")}");
        }

        /// <summary>Totals every trip that came to nothing, with the arm trials that were thrown away.</summary>
        public void Planned(String StopReason)
        {
            Say($"Stopped: {StopReason}");
            Say($"Trips looked at and dropped in the whole plan{Misses(_MissedInAll, ": ")}");
        }

        /// <summary>Writes where a route fault is.</summary>
        public void Fault(String Kind, Int32 Haul, Double X, Double Y, Double Amount)
        {
            _Faults.TryGetValue(Kind, out Int32 Before);
            _Faults[Kind] = Before + 1;
            if (Before < MOST_FAULTS)
            {
                Line(0, $"FAULT {Kind}: haul {Haul} at {X:F2}, {Y:F2} ({Amount:F2})");
            }
            else if (Before == MOST_FAULTS)
            {
                Line(0, $"FAULT {Kind}: more follow, not listed");
            }
        }

        /// <summary>Writes the finished plan.</summary>
        public void Finish(HaulBuilderResult Result, Machine Machine)
        {
            Heading("Result");
            _File.Write(Result.Summary());
            Heading("Driving");
            foreach ((RoutePhase Phase, Double Metres) in Result.Check.DistanceM)
            {
                Line(0, $"{Phase,-8} {Metres / 1000.0,9:F2} km");
            }

            Heading("Surface");
            Line(0, $"Millimetres from the design. Ground placed by hand at a well is left out.");
            SurfacePoint[] Points = Result.Surface.Where(P => P.Surface != RoadPads.HAND).ToArray();
            WriteHeights("before", Points.Select(P => P.StartM));
            WriteHeights("after", Points.Select(P => P.EndM));
            WriteHauls(Result, Machine);
            _File.WriteLine();
            Say($"Status: completed");
        }

        /// <summary>Writes why the run ended without a plan. Never throws, so the real problem is the one reported.</summary>
        public void Fail(Exception Problem)
        {
            try
            {
                _File.WriteLine();
                Say($"Status: {((Problem is OperationCanceledException) ? "canceled" : "failed")}");
                _File.WriteLine(Problem.ToString());
            }
            catch (IOException)
            {
                // The disk may be the problem.
            }
        }

        public void Dispose()
        {
            _File.Dispose();
        }

        private static String Runs(List<Run> Runs)
        {
            return String.Join(" + ", Runs.Select(R => FormattableString.Invariant($"{R.Lane}:{R.From}>{R.To} ({R.Yards:F2})")));
        }

        private static String Misses(Int64[] Counts, String Before)
        {
            String Text = String.Join(", ", Enumerable.Range(0, Counts.Length).Where(I => Counts[I] > 0).Select(I => MissNames[I] + " " + Counts[I].ToString(CultureInfo.InvariantCulture)));
            return (Text.Length == 0) ? String.Empty : Before + Text;
        }

        private void Line(Int32 Indent, FormattableString Text)
        {
            _File.WriteLine(new String(' ', Indent) + FormattableString.Invariant(Text));
        }

        private void WriteHeights(String When, IEnumerable<Double> Metres)
        {
            Double[] Mm = Metres.Select(M => M * Constants.MILLIMETERS_PER_METER).ToArray();
            Double Share(Double Limit)
            {
                return 100.0 * Mm.Count(H => Math.Abs(H) <= Limit + 1e-6) / Mm.Length;
            }

            Line(0, $"{When,-7} highest {Mm.Max():F0}, lowest {Mm.Min():F0}, RMS {Math.Sqrt(Mm.Average(H => H * H)):F1}; within 10 mm {Share(10.0):F1}%, 25 mm {Share(25.0):F1}%, 50 mm {Share(50.0):F1}%, 100 mm {Share(100.0):F1}%");
        }

        /// <summary>One line for each haul, measured from the finished route.</summary>
        private void WriteHauls(HaulBuilderResult Result, Machine Machine)
        {
            Heading("Hauls as driven");
            Line(0, $"Metres driven in each phase. Places are where the blade first drops to cut and to dump.");
            Line(0, $"{"haul",5} {"yd",6} {"return",7} {"cut",6} {"haul",7} {"fill",6} {"grade",6} {"turning",7} {"min",6} {"gal",6}  cut from, dump from");
            Int32 Phases = Enum.GetValues<RoutePhase>().Length;
            Double[] Metres = new Double[Phases];
            Int32 First = 0;
            while (First < Result.Route.Count)
            {
                Int32 Number = Result.Route[First].Haul;
                Array.Clear(Metres);
                Double Turning = 0.0;
                Double Seconds = 0.0;
                Double Gallons = 0.0;
                RoutePoint? Cut = null;
                RoutePoint? Dump = null;
                Int32 At = First;
                for (; (At < Result.Route.Count) && (Result.Route[At].Haul == Number); At += 1)
                {
                    RoutePoint To = Result.Route[At];
                    if (To.BladeDown)
                    {
                        Cut ??= (To.Phase == RoutePhase.Cut) ? To : null;
                        Dump ??= (To.Phase == RoutePhase.Fill) ? To : null;
                    }

                    if (At == 0)
                    {
                        continue;
                    }

                    RoutePoint From = Result.Route[At - 1];
                    Double Length = Geometry.Distance(From.X, From.Y, To.X, To.Y);
                    Gait Gait = RouteCheck.GaitFor(Machine, To);
                    Metres[(Int32)To.Phase] += Length;
                    Turning += To.Turning ? Length : 0.0;
                    Seconds += Length / Gait.Speed;
                    Gallons += Length / Gait.Speed * Gait.GallonsPerSecond;
                }

                Line(0, $"{Number,5} {Result.Loads[Number - 1],6:F2} {Metres[(Int32)RoutePhase.Return],7:F0} {Metres[(Int32)RoutePhase.Cut],6:F0} {Metres[(Int32)RoutePhase.Haul],7:F0} {Metres[(Int32)RoutePhase.Fill],6:F0} {Metres[(Int32)RoutePhase.Grade],6:F0} {Turning,7:F0} {Seconds / 60.0,6:F2} {Gallons,6:F3}  {Cut?.X:F1}, {Cut?.Y:F1}; {Dump?.X:F1}, {Dump?.Y:F1}");
                First = At;
            }
        }

        /// <summary>Writes every public property under its own name, so a new option is never left out.</summary>
        private void WriteObject(Object Owner, Int32 Indent)
        {
            foreach (PropertyInfo Property in Owner.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                WriteValue(Property.Name, Property.GetValue(Owner), Indent);
            }
        }

        private void WriteValue(String Name, Object? Value, Int32 Indent)
        {
            if (Value is null or "")
            {
                Line(Indent, $"{Name}: not set");
            }
            else if (Value is String or ITuple or ValueType)
            {
                Line(Indent, $"{Name}: {Show(Value)}");
            }
            else if (Value is IEnumerable Items)
            {
                Object?[] All = Items.Cast<Object?>().ToArray();
                Line(Indent, $"{Name}: {((All.Length == 0) ? "none" : All.Length.ToString(CultureInfo.InvariantCulture))}");
                for (Int32 I = 0; I < All.Length; I += 1)
                {
                    WriteValue((I + 1).ToString(CultureInfo.InvariantCulture), All[I], Indent + 2);
                }
            }
            else
            {
                Line(Indent, $"{Name}:");
                WriteObject(Value, Indent + 2);
            }
        }

        private static String Show(Object? Value)
        {
            return Value is ITuple Parts
                ? String.Join(", ", Enumerable.Range(0, Parts.Length).Select(I => Show(Parts[I])))
                : Convert.ToString(Value, CultureInfo.InvariantCulture) ?? String.Empty;
        }
    }
}

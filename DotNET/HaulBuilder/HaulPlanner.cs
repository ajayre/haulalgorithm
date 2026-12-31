using System.Runtime.InteropServices;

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

        /// <summary>Dumps worked out in order of promise. After these hardly any of the rest can still win.</summary>
        private const Int32 PROMISING = 6;

        /// <summary>Rounding allowed for, in dollars, when a run is passed over because it cannot win.</summary>
        private const Double ROUNDING = 1e-9;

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

        /// <summary>The pivot arm is only moved when at least this many full loads are waiting on it.</summary>
        private const Double LEAST_LOADS_PER_STOP = 5.0;

        /// <summary>Looks for hollows that would hold rain over the whole job, and the fewest hauls between two of them.</summary>
        private const Double HOLLOW_LOOKS = 600.0;
        private const Int32 LEAST_BETWEEN_LOOKS = 5;

        /// <summary>Places tried for the pivot arm each time it has to move.</summary>
        private const Int32 PLACES_TRIED = 4;

        /// <summary>
        /// The arm is moved while this many times the yards needed under it are still to be cut. Some of that dirt goes
        /// elsewhere, and the machine also needs room to turn beside the arm. Much more than this takes extra moves.
        /// </summary>
        private const Double HOLD_BACK = 1.75;

        private const Double AROUND = 360.0;
        private const Double PLACES_APART_DEG = 30.0;

        /// <summary>Share of the planning that goes to the field when there are roads and pads to finish after it.</summary>
        private const Double FIELD_SHARE = 0.95;

        /// <summary>Share of the field's planning that goes to the first place of the pivot arm.</summary>
        private const Double FIRST_STOP_SHARE = 0.7;

        /// <summary>Share of what is left of the bar that trying places for the pivot arm gets. Another move may follow.</summary>
        private const Double TRIALS_SHARE = 0.75;
        private const Double BEARING_EVERY_DEG = 5.0;
        private const Double BEARING_STEP_M = 5.0;

        /// <summary>Yards that the arm was in the way of count this many times over when it moves.</summary>
        private const Double NEWLY_CLEAR = 3.0;

        private readonly Ground _Ground;
        private readonly Machine _Machine;
        private readonly Clearance _Room;
        private readonly FieldLanes _Lanes;
        private readonly StepLimit _Steps;
        private readonly Hollows _Hollows;
        private readonly Double _StopYards;
        private Double _LeastLoad;
        private readonly Double _CarryRate;

        /// <summary>
        /// How the machine turns round past each station, for each direction. It depends only on the field, so it
        /// is worked out once. An empty list means there is no room.
        /// </summary>
        private readonly Drive[]?[] _Turnround;
        private readonly PivotArm? _Arm;
        private readonly DebugTrace? _Trace;
        private readonly List<PivotStop> _Stops = new List<PivotStop>();
        private Int32[] _Covered = Array.Empty<Int32>();
        private Double _Bearing;
        private Double _StopBearing;
        private Double _Turned;
        private IProgress<HaulProgress>? _Progress;
        private CancellationToken _Cancel;
        private Double _Shown;

        /// <summary>The part of the progress bar that the work in hand covers.</summary>
        private Double _ShareFrom;
        private Double _ShareTo;

        /// <summary>What the hauls being planned are for, when they are not simply the next ones. Goes before the haul number.</summary>
        private String _Purpose = String.Empty;
        private Int32 _Refresh;
        private Int32 _HollowsEvery;
        private Double _YardWorth;
        private Pose? _At;
        private Pose? _LastCut;
        private Boolean _RaisedOnly;

        /// <summary>The last matching of cuts to fills. The next one starts from it.</summary>
        private DirtGuide? _Guide;

        /// <summary>The runs of each lane. A lane is only looked at again when something in it has changed.</summary>
        private readonly List<Choice>[] _CutsOf;
        private readonly List<Choice>[] _FillsOf;

        /// <summary>Every run the next haul can choose from.</summary>
        private readonly List<Choice> _Cuts = new List<Choice>();
        private readonly List<Choice> _Fills = new List<Choice>();

        /// <summary>Dumps found, with the ones the machine cannot turn round after.</summary>
        private Int32 _Dumps;

        /// <summary>Room for each thread to note the least every dump can cost.</summary>
        private readonly ThreadLocal<Double[]> _Bounds = new ThreadLocal<Double[]>(() => Array.Empty<Double>());

        public HaulPlanner(Ground Ground, Machine Machine, Clearance Room, FieldLanes Lanes, Double StopYards, Double LeastLoad, IReadOnlyList<List<(Double X, Double Y)>> Exits, PivotArm? Arm = null, DebugTrace? Trace = null)
        {
            _Trace = Trace;
            _Arm = Arm;
            _Ground = Ground;
            _Machine = Machine;
            _Room = Room;
            _Lanes = Lanes;
            _Steps = new StepLimit(Ground, Machine, Lanes);
            _Hollows = new Hollows(Ground, Exits);
            _StopYards = StopYards;
            _LeastLoad = LeastLoad;
            _CutsOf = new List<Choice>[Lanes.LaneCount];
            _FillsOf = new List<Choice>[Lanes.LaneCount];
            _Turnround = new Drive[]?[2 * Lanes.First(Lanes.LaneCount)];

            // Carrying a yard one metre further: loaded out, and empty back.
            _CarryRate = (Machine.Haul.CostPerMetre + Machine.Return.CostPerMetre) / Machine.Bowl;
        }

        /// <summary>Why hauling stopped.</summary>
        public String StopReason { get; private set; } = String.Empty;

        public Double AverageBestCarryM { get; private set; }

        /// <summary>Where the pivot arm is parked, in order. Empty without a pivot.</summary>
        public IReadOnlyList<PivotStop> Stops
        {
            get { return _Stops; }
        }

        /// <summary>
        /// Plans every haul.
        /// </summary>
        /// <param name="Progress">Told about every haul.</param>
        /// <param name="ShareFrom">Share of the whole run that is done already.</param>
        /// <param name="ShareTo">Share of the whole run that is done when this returns.</param>
        /// <param name="Cancel">Stops the planning.</param>
        /// <returns>The hauls in order.</returns>
        public List<Haul> Plan(IProgress<HaulProgress>? Progress, Double ShareFrom, Double ShareTo, CancellationToken Cancel)
        {
            List<Haul> Hauls = new List<Haul>();
            Double Start = Math.Max(1e-6, _Ground.CutLeft(_Machine.Tolerance));
            _Refresh = Math.Clamp((Int32)(Start / _Machine.Bowl / 20.0), 5, 150);
            _HollowsEvery = Math.Max(LEAST_BETWEEN_LOOKS, (Int32)(Start / _Machine.Bowl / HOLLOW_LOOKS));
            _Progress = Progress;
            _Cancel = Cancel;

            // Nobody knows beforehand how often the arm will move, so each part gets a fair guess of the bar.
            Boolean AnyRaised = _Ground.Surface.Any(S => S > Ground.FIELD);
            Double FieldTo = AnyRaised ? ShareFrom + (FIELD_SHARE * (ShareTo - ShareFrom)) : ShareTo;
            _Shown = ShareFrom;
            _ShareFrom = ShareFrom;
            _ShareTo = (_Arm != null) ? ShareFrom + (FIRST_STOP_SHARE * (FieldTo - ShareFrom)) : FieldTo;
            DirtGuide Guide = MatchDirt(0);
            AverageBestCarryM = Guide.AverageCarryM;
            _YardWorth = DEAREST_YARD * OrdinaryYard(Guide.AverageCarryM);
            _Trace?.Say($"Best possible average carry {Guide.AverageCarryM:F1} m. A yard is worth ${_YardWorth:F3}, carrying it a metre costs ${_CarryRate:F5}. Stop at {_StopYards:F0} yd left, smallest load {_LeastLoad:F2} yd");
            _Trace?.Columns();
            if (_Arm != null)
            {
                _StopBearing = Places(Guide, null)[0].Bearing;
                Park(_StopBearing, Guide);
            }

            Work(Hauls, _Arm != null);
            MoveArm(Hauls, FieldTo);
            if ((_Arm != null) && (_Stops.Count == 0))
            {
                // Nowhere better to put the arm, so there is no use holding dirt back for the ground under it.
                _Trace?.Say($"Nowhere better for the arm. Dirt is no longer held back for the ground under it");
                _ShareFrom = _Shown;
                _ShareTo = FieldTo;
                Work(Hauls);
                MoveArm(Hauls, FieldTo);
            }

            if (AnyRaised)
            {
                // The field is done as far as it can be. Whatever dirt is left can still finish the roads and pads.
                FinishRaised();
                _Purpose = "Finishing roads and pads, ";
                _ShareFrom = FieldTo;
                _ShareTo = ShareTo;
                Work(Hauls);
                MoveArm(Hauls, ShareTo);
            }

            Double Over = _Ground.CutLeft(_Machine.Tolerance, _Lanes.Reachable) - _StopYards;
            StopReason = (Over <= 0.0)
                ? "The stop point was reached."
                : ((_Arm != null) && (Over <= LEAST_LOADS_PER_STOP * _Machine.Bowl))
                ? "The little left above the stop point is not worth another move of the pivot arm."
                : "What is left would take loads smaller than the smallest allowed, or cost far more than it is worth." + (_RaisedOnly ? " The roads and pads are as finished as the scraper can make them." : String.Empty);
            if (_Arm != null)
            {
                EndStop(Hauls.Count);
            }

            _Trace?.Planned(StopReason);
            return Hauls;
        }

        /// <summary>
        /// Makes the best haul there is, over and over, until the stop point or until none is worth making.
        /// With <paramref name="HoldBack"/> it also stops while there is still enough dirt to fill the ground the pivot
        /// arm is parked on. Otherwise that ground comes last, and whatever the field is short of ends up as one deep strip there.
        /// </summary>
        private void Work(List<Haul> Hauls, Boolean HoldBack = false)
        {
            Double First = _Ground.CutLeft(_Machine.Tolerance, _Lanes.Reachable);
            Double ToMove = Math.Max(1e-6, First - (_RaisedOnly ? 0.0 : _StopYards + (HoldBack ? UnderArm() : 0.0)));
            Boolean Looked = false;
            while (true)
            {
                _Cancel.ThrowIfCancellationRequested();
                if ((Hauls.Count % _Refresh) == 0)
                {
                    DirtGuide Guide = MatchDirt(Hauls.Count);
                    _Lanes.Measure(Guide);
                    _Trace?.Say($"Dirt matched again after haul {Hauls.Count}: best possible average carry {Guide.AverageCarryM:F1} m");
                }

                if (!Looked || ((Hauls.Count % _HollowsEvery) == 0))
                {
                    Looked = true;
                    _Hollows.Look();
                    _Lanes.Measure(_Hollows);
                }

                Double Left = _Ground.CutLeft(_Machine.Tolerance, _Lanes.Reachable);
                Tell((First - Left) / ToMove, $"{HaulName(Hauls.Count)}: {Math.Max(0.0, Left - (_RaisedOnly ? 0.0 : _StopYards)):N0} CY left to move");
                if (!_RaisedOnly && (Left <= _StopYards + (HoldBack ? UnderArm() : 0.0)))
                {
                    _Trace?.Say($"Enough cut. {Left:F1} yd left, stop point {_StopYards:F1} yd, held back for under the arm {(HoldBack ? UnderArm() : 0.0):F1} yd");
                    return;
                }

                _Trace?.Look();
                _Steps.Look();
                Haul? Next = Best();
                if ((Next == null) && _Steps.Limits)
                {
                    // Ground that cannot be brought level with its surroundings first is better finished than left.
                    _Steps.Eased = true;
                    Next = Best();
                    _Steps.Eased = false;
                    if (Next != null)
                    {
                        _Trace?.Say($"Nothing left to do within the step limit, so it is eased for haul {Hauls.Count + 1}");
                    }
                }

                if (Next == null)
                {
                    _Trace?.NoHaul(Left);
                    return;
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
                _Trace?.Chose(Hauls.Count, Next, _Machine.Bowl, _Ground.CutLeft(_Machine.Tolerance, _Lanes.Reachable));
                _LastCut = Entry(Next.Cuts[0]);
                Run Last = Next.Fills[0];
                _At = _Lanes.At(Last.Lane, Last.From, -Last.Direction, _Machine.Lead);
            }
        }

        /// <summary>
        /// Moves the pivot arm for as long as that is worth it. Each time, every haul is planned with the arm in several
        /// places, and the place where the most dirt gets moved is kept. For the roads and pads alone it is moved once at
        /// most, and only when it has not been moved yet. After one move every place has been clear of the arm for a while.
        /// </summary>
        private void MoveArm(List<Haul> Hauls, Double ShareTo)
        {
            String Purpose = _Purpose;
            Double Worthwhile = (_RaisedOnly ? 1.0 : LEAST_LOADS_PER_STOP) * _Machine.Bowl;
            while ((_Arm != null) && (_RaisedOnly ? (_Stops.Count == 0) : (_Ground.CutLeft(_Machine.Tolerance, _Lanes.Reachable) - _StopYards > Worthwhile)))
            {
                Double[] Before = (Double[])_Ground.Delta.Clone();
                Double Bearing = _Bearing;
                Pose? At = _At;
                Pose? LastCut = _LastCut;
                DirtGuide Guide = MatchDirt(Hauls.Count);
                (Double Bearing, List<Haul> Hauls, Double Yards, Double[] After, Pose? At, Pose? LastCut)? Most = null;
                List<Double> Places = PlacesToTry(Guide);
                Double From = _Shown;
                Double Each = (ShareTo - From) * TRIALS_SHARE / Math.Max(1, Places.Count);
                for (Int32 N = 0; N < Places.Count; N += 1)
                {
                    Double Place = Places[N];
                    _Purpose = $"Trying pivot arm position {N + 1} of {Places.Count}, ";
                    _ShareFrom = From + (N * Each);
                    _ShareTo = _ShareFrom + Each;
                    Array.Copy(Before, _Ground.Delta, Before.Length);
                    _Ground.AllTouched = true;
                    _At = At;
                    _LastCut = LastCut;
                    _Trace?.Say($"Trial: arm at {Place:F0} deg. The hauls that follow are only kept if this place is chosen");
                    Park(Place, Guide);
                    List<Haul> Tried = new List<Haul>(Hauls);
                    Work(Tried);
                    Double Yards = Tried.Skip(Hauls.Count).Sum(H => H.Yards);
                    _Trace?.Say($"Trial over: arm at {Place:F0} deg moves {Yards:F0} yd in {Tried.Count - Hauls.Count} hauls. At least {Worthwhile:F0} yd are needed to move the arm");
                    if ((Yards >= Worthwhile) && ((Most == null) || (Yards > Most.Value.Yards)))
                    {
                        Most = (Place, Tried, Yards, (Double[])_Ground.Delta.Clone(), _At, _LastCut);
                    }
                }

                _Purpose = Purpose;
                Array.Copy(Most?.After ?? Before, _Ground.Delta, Before.Length);
                _Ground.AllTouched = true;
                _At = At;
                if (Most == null)
                {
                    _LastCut = LastCut;
                    _Trace?.Say($"No trial kept. The arm stays at {Bearing:F0} deg");
                    Park(Bearing, MatchDirt(Hauls.Count));
                    return;
                }

                EndStop(Hauls.Count);
                _Turned = Turn(Bearing, Most.Value.Bearing);
                _StopBearing = Most.Value.Bearing;
                _Trace?.Say($"Kept: arm turned {_Turned:F0} deg to {_StopBearing:F0} deg for hauls {Hauls.Count + 1} to {Most.Value.Hauls.Count}");
                Hauls.AddRange(Most.Value.Hauls.Skip(Hauls.Count).ToList());
                _At = Most.Value.At;
                _LastCut = Most.Value.LastCut;
                Park(Most.Value.Bearing, MatchDirt(Hauls.Count));
            }
        }

        /// <summary>
        /// Parks the pivot arm and finds again where the machine can work. The arm then stays put until every haul
        /// worth making beside it has been made. That is what keeps the moves few.
        /// </summary>
        private void Park(Double Bearing, DirtGuide Guide)
        {
            _Bearing = Bearing;
            _Covered = Enumerable.Range(0, _Ground.Count).Where(I => _Lanes.Reachable[I] && (_Arm!.Room(_Ground.X[I], _Ground.Y[I], Bearing) < 0.0)).ToArray();
            _Room.Park(_Arm!, Bearing);
            _Lanes.Resurvey();
            _Lanes.Measure(Guide);
            Array.Clear(_Turnround);
            _Trace?.Say($"Arm parked at {Bearing:F0} deg, keeping the machine off {_Covered.Length} points");
        }

        /// <summary>Matches the cuts that are left to the fills that are left, and tells the user how that is going.</summary>
        private DirtGuide MatchDirt(Int32 HaulsMade)
        {
            Int32 Told = -1;
            return _Guide = new DirtGuide(_Ground, Done =>
            {
                _Cancel.ThrowIfCancellationRequested();
                Int32 Percent = (Int32)(Done * 100.0);
                if (Percent != Told)
                {
                    Told = Percent;
                    Tell(0.0, (HaulsMade == 0) ? $"Matching cuts to the nearest fills: {Percent}%" : $"{HaulName(HaulsMade)}: matching what is left to the nearest fills, {Percent}%");
                }
            }, _Guide);
        }

        /// <summary>The next haul, in words for the user.</summary>
        private String HaulName(Int32 HaulsMade)
        {
            return $"{_Purpose}{((_Purpose.Length == 0) ? "Haul" : "haul")} {HaulsMade + 1:N0}";
        }

        /// <summary>Tells the user what is being done, and how much of the work in hand is done, from 0 to 1.</summary>
        private void Tell(Double Done, String Doing)
        {
            _Shown = Math.Max(_Shown, _ShareFrom + ((_ShareTo - _ShareFrom) * Math.Clamp(Done, 0.0, 1.0)));
            _Progress?.Report(new HaulProgress(_Shown, Doing));
        }

        /// <summary>Yards still needed on the ground the parked arm keeps the machine off.</summary>
        private Double UnderArm()
        {
            Double Sum = 0.0;
            foreach (Int32 I in _Covered)
            {
                if (_Ground.Delta[I] < -_Machine.Tolerance)
                {
                    Sum -= _Ground.Delta[I];
                }
            }

            return Sum * _Ground.YardsPerMetre * HOLD_BACK;
        }

        /// <summary>
        /// Places to park the arm, the best first. A place is as good as the yards the arm leaves clear there,
        /// and yards that were in its way at <paramref name="Before"/> count more.
        /// </summary>
        private List<(Double Bearing, Double Yards)> Places(DirtGuide Guide, Double? Before)
        {
            Boolean Clear((Double FromX, Double FromY, Double ToX, Double ToY, Double Yards) Trip, Double Bearing)
            {
                Int32 Steps = (Int32)(Geometry.Distance(Trip.FromX, Trip.FromY, Trip.ToX, Trip.ToY) / BEARING_STEP_M) + 1;
                for (Int32 N = 0; N <= Steps; N += 1)
                {
                    Double T = N / (Double)Steps;
                    if (_Arm!.Room(Trip.FromX + (T * (Trip.ToX - Trip.FromX)), Trip.FromY + (T * (Trip.ToY - Trip.FromY)), Bearing) < 0.0)
                    {
                        return false;
                    }
                }

                return true;
            }

            HashSet<(Double FromX, Double FromY, Double ToX, Double ToY, Double Yards)> Waiting = Guide.Trips.Where(T => (Before != null) && !Clear(T, Before.Value)).ToHashSet();
            return Enumerable.Range(0, (Int32)(AROUND / BEARING_EVERY_DEG))
                .Select(N => N * BEARING_EVERY_DEG)
                .Select(Bearing => (Bearing, Yards: Guide.Trips.Where(T => Clear(T, Bearing)).Sum(T => Waiting.Contains(T) ? NEWLY_CLEAR * T.Yards : T.Yards)))
                .OrderByDescending(P => P.Yards)
                .ThenBy(P => P.Bearing)
                .ToList();
        }

        /// <summary>The most promising places to move the arm to, well apart from each other, and clear of the machine where it stands.</summary>
        private List<Double> PlacesToTry(DirtGuide Guide)
        {
            List<Double> Found = new List<Double>();
            foreach ((Double Bearing, _) in Places(Guide, _Bearing))
            {
                if (((_At == null) || (_Arm!.Room(_At.Value.X, _At.Value.Y, Bearing) >= 0.0))
                    && (Apart(Bearing, _Bearing) > BEARING_EVERY_DEG)
                    && Found.All(F => Apart(F, Bearing) >= PLACES_APART_DEG))
                {
                    Found.Add(Bearing);
                }

                if (Found.Count == PLACES_TRIED)
                {
                    break;
                }
            }

            return Found;
        }

        private static Double Apart(Double A, Double B)
        {
            Double Gap = Math.Abs(A - B) % AROUND;
            return Math.Min(Gap, AROUND - Gap);
        }

        /// <summary>Notes the hauls made with the arm in one place.</summary>
        private void EndStop(Int32 Hauls)
        {
            Int32 First = (_Stops.Count == 0) ? 1 : _Stops[^1].LastHaul + 1;
            if (Hauls >= First)
            {
                _Stops.Add(new PivotStop(First, Hauls, _StopBearing, _Turned));
            }
        }

        /// <summary>Degrees to turn the arm, clockwise when positive: the short way round, unless the machine is standing in it.</summary>
        private Double Turn(Double From, Double To)
        {
            if (_Stops.Count == 0)
            {
                return 0.0;
            }

            Double Clockwise = (To - From + AROUND) % AROUND;
            Double Short = (Clockwise <= AROUND * Constants.HALF_SCALE) ? Clockwise : Clockwise - AROUND;
            Int32 Steps = (Int32)Math.Ceiling(Math.Abs(Short));
            Boolean Hit = (_At != null) && Enumerable.Range(0, Steps + 1).Any(N => _Arm!.Room(_At.Value.X, _At.Value.Y, From + (Short * N / Math.Max(1, Steps))) < 0.0);
            return Hit ? Short - (Math.Sign(Short) * AROUND) : Short;
        }

        private void FinishRaised()
        {
            _RaisedOnly = true;
            _YardWorth *= RAISED_WORTH;
            _LeastLoad *= RAISED_LOAD;
            Array.Fill(_Lanes.Stale, true);
            _Trace?.Say($"Field done. Finishing roads and pads: a yard is worth ${_YardWorth:F3}, smallest load {_LeastLoad:F2} yd");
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

        /// <summary>A run that could be made, with what the search asks about it over and over.</summary>
        /// <param name="Run">The run.</param>
        /// <param name="Entry">Where the machine must be before it.</param>
        /// <param name="Rate">The most carrying worth any yard of it has.</param>
        /// <param name="Score">What a cut costs, less what it is worth. Zero for a dump.</param>
        /// <param name="Turns">True when the machine can turn round after it. Always true for a cut.</param>
        private readonly record struct Choice(Run Run, Pose Entry, Double Rate, Double Score, Boolean Turns);

        /// <summary>
        /// Lists every run the next haul can choose from. Only the lanes that have changed are looked at again.
        /// While the step limit is eased every lane is, and that list is not kept.
        /// </summary>
        private void ListRuns()
        {
            List<Choice>[] CutsOf = _Steps.Eased ? new List<Choice>[_Lanes.LaneCount] : _CutsOf;
            List<Choice>[] FillsOf = _Steps.Eased ? new List<Choice>[_Lanes.LaneCount] : _FillsOf;
            Int32[] Do = Enumerable.Range(0, _Lanes.LaneCount).Where(L => _Steps.Eased || _Lanes.Stale[L]).ToArray();
            Parallel.For(0, Do.Length, N =>
            {
                Int32 Lane = Do[N];
                CutsOf[Lane] = Starts(Lane, true).Select(R => new Choice(R, Entry(R), Rate(R, true), CutScore(R), true)).ToList();
                FillsOf[Lane] = Starts(Lane, false).Select(R => new Choice(R, Entry(R), Rate(R, false), 0.0, CanTurn(R))).ToList();
            });
            if (!_Steps.Eased)
            {
                Array.Clear(_Lanes.Stale);
            }

            _Cuts.Clear();
            _Fills.Clear();
            _Dumps = 0;
            for (Int32 Lane = 0; Lane < _Lanes.LaneCount; Lane += 1)
            {
                _Cuts.AddRange(CutsOf[Lane]);
                _Fills.AddRange(FillsOf[Lane].Where(C => C.Turns));
                _Dumps += FillsOf[Lane].Count;
            }
        }

        /// <summary>The most carrying worth any yard of a run has, a hair over so rounding never makes it too little.</summary>
        private Double Rate(in Run Run, Boolean Cutting)
        {
            Double[] Yards = Cutting ? _Lanes.CutYards : _Lanes.FillYards;
            Double[] Worth = Cutting ? _Lanes.CutWorth : _Lanes.FillWorth;
            Int32 First = _Lanes.First(Run.Lane);
            Double Most = 0.0;
            for (Int32 S = Math.Min(Run.From, Run.To); S <= Math.Max(Run.From, Run.To); S += 1)
            {
                if (Yards[First + S] > 0.0)
                {
                    Most = Math.Max(Most, Worth[First + S] / Yards[First + S]);
                }
            }

            return Most * (1.0 + 1e-9);
        }

        private Haul? Best()
        {
            ListRuns();
            if (_Cuts.Count == 0)
            {
                return null;
            }

            if (_Fills.Count == 0)
            {
                _Trace?.Found(new DebugTrace.Search(_Cuts.Count, 0, _Dumps, 0, 0, 0.0, 0.0, 0.0, 0.0));
                return null;
            }

            Double[] Score = new Double[_Cuts.Count];
            Parallel.For(0, _Cuts.Count, I =>
            {
                Double Drive = (_At == null) ? 0.0 : Cheapest(_At.Value, _Cuts[I].Entry, false);
                Score[I] = Drive + Wander(_Cuts[I].Run) + _Cuts[I].Score;
            });
            Int32[] Order = Enumerable.Range(0, _Cuts.Count).OrderBy(I => Score[I]).ThenBy(I => I).ToArray();
            Int32 Looked = 0;
            Double BestScore = 0.0;
            Double NextScore = 0.0;
            Double DriveIn = 0.0;
            Int32 Trips = 0;
            Haul? Chosen = null;

            // Usually the first batch decides it. Later batches only matter when the machine is boxed in.
            while ((Chosen == null) && (Looked < Order.Length))
            {
                List<(Run Cut, Double Drive)> Batch = new List<(Run Cut, Double Drive)>();
                while ((Batch.Count < CUTS_TRIED) && (Looked < Order.Length))
                {
                    Run Cut = _Cuts[Order[Looked]].Run;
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
                    else
                    {
                        _Trace?.Missed(Miss.NoWayToCut);
                    }
                }

                (Double Score, Haul? Haul)[] Found = new (Double Score, Haul? Haul)[Batch.Count];
                Parallel.For(0, Batch.Count, new ParallelOptions(), I =>
                {
                    Found[I] = Complete(Batch[I].Cut, Batch[I].Drive);
                });
                for (Int32 I = 0; I < Found.Length; I += 1)
                {
                    (Double Score, Haul? Haul) Trip = Found[I];
                    if ((Trip.Haul != null) && (Trip.Score < BestScore))
                    {
                        NextScore = BestScore;
                        BestScore = Trip.Score;
                        Chosen = Trip.Haul;
                        DriveIn = Batch[I].Drive;
                    }
                    else if (Trip.Haul != null)
                    {
                        NextScore = Math.Min(NextScore, Trip.Score);
                    }
                }

                Trips += Found.Length;
            }

            if (_Trace != null)
            {
                Double Strayed = (Chosen == null) ? 0.0 : Wander(Chosen.Cuts[0]);
                _Trace.Found(new DebugTrace.Search(_Cuts.Count, Score.Count(S => S < 0.0), _Dumps, _Fills.Count, Trips, BestScore, NextScore, DriveIn - Strayed, Strayed));
            }

            return Chosen;
        }

        /// <summary>Builds the best whole trip that starts with one cut. The haul is null when there is none.</summary>
        private (Double Score, Haul? Haul) Complete(Run First, Double Drive)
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
                foreach (ref readonly Choice C in CollectionsMarshal.AsSpan(_Cuts))
                {
                    Run Cut = C.Run;
                    if (Lowering && !Cut.Raised)
                    {
                        continue;
                    }

                    Pose In = C.Entry;
                    Double Away = Geometry.Distance(Out.X, Out.Y, In.X, In.Y);
                    if (Away > SECOND_CUT_REACH_M)
                    {
                        continue;
                    }

                    // The best this cut could be. When that is not good enough there is no need to work it out.
                    Double Bound = (Cut.Yards > _Machine.Bowl - Load) ? -(_Machine.Bowl - Load) * ((_CarryRate * C.Rate) + _YardWorth) : C.Score;
                    if (((Away + (2.0 * _Machine.Lead)) * _Machine.Haul.CostPerMetre) + Bound > Best + ROUNDING)
                    {
                        continue;
                    }

                    if (ClashAny(Dig, Cut))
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
                Int32 BestAt = -1;
                ReadOnlySpan<Choice> Choices = CollectionsMarshal.AsSpan(_Fills);
                if (_Bounds.Value!.Length < Choices.Length)
                {
                    _Bounds.Value = new Double[Choices.Length * 2];
                }

                // The least each dump could cost: straight there, and every yard dropped where it is worth the most.
                Span<Double> Bounds = _Bounds.Value.AsSpan(0, Choices.Length);
                for (Int32 N = 0; N < Choices.Length; N += 1)
                {
                    ref readonly Choice C = ref Choices[N];
                    if (Raising && !C.Run.Raised)
                    {
                        Bounds[N] = Double.MaxValue;
                        continue;
                    }

                    Double Air = (Geometry.Distance(From.X, From.Y, C.Entry.X, C.Entry.Y) + (2.0 * _Machine.Lead)) * _Machine.Haul.CostPerMetre;
                    Bounds[N] = Air + ((C.Run.Yards > Aboard)
                        ? -_CarryRate * Aboard * C.Rate
                        : (C.Run.Length * (_Machine.Fill.CostPerMetre + _Machine.Grade.CostPerMetre)) - (_CarryRate * C.Run.Worth) + ((Aboard - C.Run.Yards) * _YardWorth * 0.25));
                }

                // The most promising few first, and then the rest in order, passing over all that cannot win.
                for (Int32 Turn = 0, Next = -1; ; Turn += 1)
                {
                    Int32 N;
                    if (Turn < PROMISING)
                    {
                        N = -1;
                        Double Lowest = Double.MaxValue;
                        for (Int32 K = 0; K < Bounds.Length; K += 1)
                        {
                            if (Bounds[K] < Lowest)
                            {
                                Lowest = Bounds[K];
                                N = K;
                            }
                        }

                        if ((N < 0) || (Lowest > Best + ROUNDING))
                        {
                            break;
                        }
                    }
                    else
                    {
                        do
                        {
                            Next += 1;
                        }
                        while ((Next < Bounds.Length) && ((Bounds[Next] == Double.MaxValue) || (Bounds[Next] > Best + ROUNDING)));
                        if (Next >= Bounds.Length)
                        {
                            break;
                        }

                        N = Next;
                    }

                    Bounds[N] = Double.MaxValue;
                    Run Fill = Choices[N].Run;
                    if (ClashAny(Dump, Fill))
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
                    // Of two that cost the same, the first in the list is taken.
                    Double Cost = Path(From, Choices[N].Entry, true, (Best == Double.MaxValue) ? Best : Best - Rest + ROUNDING).Cost;
                    if ((Cost < Double.MaxValue) && ((Cost + Rest < Best) || ((Cost + Rest == Best) && (N < BestAt))) && CanTurn(Part) && CanGradeBack(Part, Dump))
                    {
                        Best = Cost + Rest;
                        Drop = Part;
                        BestAt = N;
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
                return Nothing(Miss.NoDump);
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
                    return Nothing(Miss.NoRoomInDump);
                }
            }

            if ((Dig.Count == 0) || (Score >= 0.0) || (Dig.Sum(R => R.Yards) < _LeastLoad))
            {
                return Nothing((Dig.Count == 0) ? Miss.NoRoomInDump : (Score >= 0.0) ? Miss.NotWorthIt : Miss.TooSmall);
            }

            // A shortened cut has to end where the machine can drive off, so it can come up a little light.
            Double Over = Dump.Sum(R => R.Yards) - Dig.Sum(R => R.Yards);
            if (Over >= Dump[^1].Yards)
            {
                return Nothing(Miss.TooSmall);
            }

            Dump[^1] = Dump[^1] with { Yards = Dump[^1].Yards - Over };
            List<Drive[]>? Drives = Join(Dig, Dump);
            return (Drives == null) ? Nothing(Miss.CannotJoin) : (Score, new Haul { Cuts = Dig, Fills = Dump, Drives = Drives });
        }

        /// <summary>No trip, and why.</summary>
        private (Double Score, Haul? Haul) Nothing(Miss Why)
        {
            _Trace?.Missed(Why);
            return (0.0, null);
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

        /// <summary>
        /// True when the machine, having graded back over a dump, can go on to grade back over the one before it.
        /// </summary>
        private Boolean CanGradeBack(in Run Run, List<Run> Before)
        {
            return (Before.Count == 0) || (Path(Entry(Run).Reversed, Exit(Before[^1]).Reversed, false).Cost < Double.MaxValue);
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

        /// <summary>Every place in a lane where a run could usefully start, with the best run from there.</summary>
        private List<Run> Starts(Int32 Lane, Boolean Cutting)
        {
            Double[] Work = Cutting ? _Lanes.CutWork : _Lanes.FillWork;
            Int32 Every = (Int32)(START_EVERY_M / FieldLanes.STATION);
            List<Run> Runs = new List<Run>();
            Int32 First = _Lanes.First(Lane);
            Int32 Count = _Lanes.Stations(Lane);
            for (Int32 Direction = -1; Direction <= 1; Direction += 2)
            {
                Int32 Unbroken = 0;
                for (Int32 N = 0; N < Count; N += 1)
                {
                    Int32 S = (Direction > 0) ? N : Count - 1 - N;
                    if (!(Work[First + S] > 0.0) || !_Lanes.Lead(First + S, -Direction) || _Steps.TooFar(First + S, Cutting))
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

            return Runs;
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
                if (!_Lanes.Pass(K) || ((Work[K] > 0.0) && _Steps.TooFar(K, Cutting)))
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

        private Boolean ClashAny(List<Run> Taken, in Run Run)
        {
            foreach (Run R in Taken)
            {
                if (Clash(R, Run))
                {
                    return true;
                }
            }

            return false;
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

namespace HaulBuilder
{
    /// <summary>What the machine is doing.</summary>
    public enum RoutePhase
    {
        /// <summary>Driving empty to the next cut or to a grading run, blade up.</summary>
        Return = 0,

        /// <summary>Digging.</summary>
        Cut = 1,

        /// <summary>Carrying dirt, blade up.</summary>
        Haul = 2,

        /// <summary>Dumping.</summary>
        Fill = 3,

        /// <summary>Grading back over a dump.</summary>
        Grade = 4,
    }

    /// <summary>One step of the route. The machine drives in a straight line from the point before it.</summary>
    /// <param name="Haul">Haul number, from 1.</param>
    /// <param name="Phase">What the machine is doing on the way here.</param>
    /// <param name="X">Easting in project metres.</param>
    /// <param name="Y">Northing in project metres.</param>
    /// <param name="HeadingDeg">Compass heading, clockwise from north.</param>
    /// <param name="Turning">True on a full-lock turn.</param>
    /// <param name="Run">Counts blade-down runs through the job, from 1. Zero with the blade up.</param>
    public readonly record struct RoutePoint(
        Int32 Haul,
        RoutePhase Phase,
        Double X,
        Double Y,
        Double HeadingDeg,
        Boolean Turning,
        Int32 Run)
    {
        /// <summary>Gets a value indicating whether the blade is down.</summary>
        public Boolean BladeDown
        {
            get { return Run > 0; }
        }
    }

    /// <summary>One blade-down run in the result.</summary>
    /// <param name="Run">Run number, matching <see cref="RoutePoint.Run"/>.</param>
    /// <param name="Haul">Haul number, from 1.</param>
    /// <param name="Phase">Cut, fill or grade.</param>
    /// <param name="Bcy">Bank yards moved. Zero when grading.</param>
    /// <param name="WidthM">Width of ground the run covers.</param>
    /// <param name="Surface">Zero for open field, or the number of the road or pad being built.</param>
    public readonly record struct RouteRun(Int32 Run, Int32 Haul, RoutePhase Phase, Double Bcy, Double WidthM, Int32 Surface);

    /// <summary>Turns the chosen hauls into the line the machine follows.</summary>
    internal sealed class RouteWriter
    {
        private const Double STEP = 0.5;

        private readonly FieldLanes _Lanes;
        private readonly Machine _Machine;
        private readonly Ground _Ground;
        private readonly List<RoutePoint> _Points = new List<RoutePoint>();
        private readonly List<RouteRun> _Runs = new List<RouteRun>();
        private Pose _At;
        private Boolean _Started;

        public RouteWriter(FieldLanes Lanes, Machine Machine, Ground Ground)
        {
            _Lanes = Lanes;
            _Machine = Machine;
            _Ground = Ground;
        }

        public (List<RoutePoint> Points, List<RouteRun> Runs) Write(List<Haul> Hauls)
        {
            for (Int32 H = 0; H < Hauls.Count; H += 1)
            {
                Haul Haul = Hauls[H];
                Int32 Drive = 0;
                Int32 Done = 0;
                RoutePhase Up = RoutePhase.Return;
                foreach (Run Cut in Haul.Cuts)
                {
                    Travel(H + 1, Haul.Drives[Drive++], Up);
                    Work(H + 1, Cut, Haul.Pieces[Done++], false, RoutePhase.Cut, Up, RoutePhase.Haul);
                    Up = RoutePhase.Haul;
                }

                for (Int32 F = 0; F < Haul.Fills.Count; F += 1)
                {
                    Travel(H + 1, Haul.Drives[Drive++], RoutePhase.Haul);
                    Boolean Last = F == Haul.Fills.Count - 1;
                    Work(H + 1, Haul.Fills[F], Haul.Pieces[Haul.Cuts.Count + F], false, RoutePhase.Fill, RoutePhase.Haul, Last ? RoutePhase.Return : RoutePhase.Haul);
                }

                for (Int32 F = Haul.Fills.Count - 1; F >= 0; F -= 1)
                {
                    Travel(H + 1, Haul.Drives[Drive++], RoutePhase.Return);
                    Work(H + 1, Haul.Fills[F], Haul.Pieces[Haul.Cuts.Count + F], true, RoutePhase.Grade, RoutePhase.Return, RoutePhase.Return);
                }
            }

            return (_Points, _Runs);
        }

        private void Travel(Int32 Haul, Drive[] Drives, RoutePhase Phase)
        {
            foreach (Drive Drive in Drives)
            {
                foreach ((Int32 Move, Double Length) in Dubins.Moves(Drive))
                {
                    Go(Haul, Phase, Move, Length, 0);
                }
            }
        }

        /// <summary>Straight in, along the run with the blade down on each piece, and straight out.</summary>
        private void Work(Int32 Haul, Run Run, List<Piece> Pieces, Boolean Back, RoutePhase Phase, RoutePhase In, RoutePhase Out)
        {
            Pose Start = Back
                ? _Lanes.At(Run.Lane, Run.To, -Run.Direction, -_Machine.Lead)
                : _Lanes.At(Run.Lane, Run.From, Run.Direction, -_Machine.Lead);
            _At = Start;
            if (!_Started)
            {
                _Started = true;
                Add(Haul, In, false, 0);
            }

            Go(Haul, In, 0, _Machine.Lead, 0);
            Int32 At = Back ? Run.To : Run.From;
            foreach (Piece Piece in Back ? Enumerable.Reverse(Pieces) : Pieces)
            {
                Int32 First = Back ? Piece.To : Piece.From;
                Int32 Last = Back ? Piece.From : Piece.To;

                // Over a road the blade is up but the machine keeps its working pace.
                Go(Haul, Phase, 0, Math.Abs(First - At) * FieldLanes.STATION, 0);
                Int32 Number = _Runs.Count + 1;
                _Runs.Add(new RouteRun(
                    Number,
                    Haul,
                    Phase,
                    (Phase == RoutePhase.Grade) ? 0.0 : Piece.Yards,
                    _Lanes.Pitch(Run.Lane),
                    _Lanes.SurfaceOf(Run.Lane)));
                Int32 Stations = Math.Abs(Last - First) + 1;
                Go(Haul, Phase, 0, Stations * FieldLanes.STATION, Number);
                At = Last + Math.Sign(Back ? Run.From - Run.To : Run.To - Run.From);
            }

            // The run can end a little past the last place the blade was down, where there is room to drive off.
            Int32 End = Back ? Run.From : Run.To;
            Int32 Way = Math.Sign(Back ? Run.From - Run.To : Run.To - Run.From);
            Go(Haul, Phase, 0, Math.Max(0, ((End - At) * Way) + Math.Abs(Way)) * FieldLanes.STATION, 0);

            Go(Haul, Out, 0, _Machine.Lead, 0);
        }

        private void Go(Int32 Haul, RoutePhase Phase, Int32 Move, Double Length, Int32 Run)
        {
            if (Length < 1e-4)
            {
                return;
            }

            Pose Start = _At;
            Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Length / STEP));
            for (Int32 N = 1; N <= Steps; N += 1)
            {
                _At = Dubins.Advance(Start, Move, Length * N / Steps, _Machine.Radius);
                Add(Haul, Phase, Move != 0, Run);
            }
        }

        private void Add(Int32 Haul, RoutePhase Phase, Boolean Turning, Int32 Run)
        {
            Double Compass = (90.0 - (_At.Heading * Constants.DEGREES_PER_HALF_TURN / Math.PI)) % Constants.DEGREES_PER_TURN;
            _Points.Add(new RoutePoint(
                Haul,
                Phase,
                _At.X + _Ground.OriginX,
                _At.Y + _Ground.OriginY,
                (Compass < 0.0) ? Compass + Constants.DEGREES_PER_TURN : Compass,
                Turning,
                Run));
        }
    }
}

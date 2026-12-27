namespace HaulBuilder
{
    /// <summary>A stretch of road, and whether the machine can build it.</summary>
    /// <param name="Segment">The stretch lies between this vertex and the next one.</param>
    /// <param name="FromM">Where it starts, in metres from the first vertex of the segment.</param>
    /// <param name="ToM">Where it ends.</param>
    /// <param name="CanBuild">False when some blade width across the road cannot be driven.</param>
    public readonly record struct RoadStretch(Int32 Segment, Double FromM, Double ToM, Boolean CanBuild);

    /// <summary>Whether a road can be built through a place.</summary>
    public enum RoadReach : byte
    {
        /// <summary>Not part of the field.</summary>
        OutsideField = 0,

        /// <summary>A road can be built there in any direction.</summary>
        AnyDirection = 1,

        /// <summary>A road can be built there in some directions only, such as alongside the field edge.</summary>
        SomeDirections = 2,

        /// <summary>No road can be built there in any direction.</summary>
        Nowhere = 3,
    }

    /// <summary>A map of where roads can be built. Rows run north and columns run east.</summary>
    public sealed class RoadReachMap
    {
        /// <summary>Gets the easting of the west side of the map, in project metres.</summary>
        public Double WestM { get; internal init; }

        /// <summary>Gets the northing of the south side of the map, in project metres.</summary>
        public Double SouthM { get; internal init; }

        /// <summary>Gets the size of a cell in metres.</summary>
        public Double CellM { get; internal init; }

        /// <summary>Gets the cells across the map.</summary>
        public Int32 Width { get; internal init; }

        /// <summary>Gets the cells up the map.</summary>
        public Int32 Height { get; internal init; }

        /// <summary>Gets the cells, row by row from the south-west corner.</summary>
        public IReadOnlyList<RoadReach> Cells { get; internal init; } = Array.Empty<RoadReach>();
    }

    /// <summary>
    /// Tells which parts of a road the machine has room to build, before any haul is planned.
    /// It uses the planner's own rules: every blade width needs a straight run in, a straight run out and room to turn.
    /// Only the field edge and the keep-out areas count. Wells and the pivot are left to the planner, which builds round them.
    /// </summary>
    public sealed class RoadChecker
    {
        /// <summary>Directions tried at each place on the map, over half a turn.</summary>
        private const Int32 DIRECTIONS = 12;

        private readonly HaulBuilderOptions _Options;
        private readonly Machine _Machine;
        private readonly Clearance _Room;
        private readonly Double _OriginX;
        private readonly Double _OriginY;
        private readonly Double _WidthM;
        private readonly Double _HeightM;

        /// <summary>Initializes a new instance of the <see cref="RoadChecker"/> class.</summary>
        /// <param name="Options">The machine, how far it may leave the field, and the keep-out areas.</param>
        /// <param name="Field">The survey.</param>
        public RoadChecker(HaulBuilderOptions Options, AgdField Field)
        {
            Options.Validate();
            Ground Ground = Ground.FromField(Field);
            _Options = Options;
            _Machine = new Machine(Options);
            _Room = new Clearance(Ground, _Machine, Options.LeaveFieldFt * Constants.FEET_TO_METERS, Options.KeepOut, Array.Empty<(Double X, Double Y, Double Radius)>());
            _OriginX = Ground.OriginX;
            _OriginY = Ground.OriginY;
            _WidthM = Ground.X.Max() + Ground.Spacing;
            _HeightM = Ground.Y.Max() + Ground.Spacing;
        }

        /// <summary>Gives the blade widths across a road. The reach of the machine depends on nothing else about it.</summary>
        /// <param name="Road">The road. Only its bed, height and side slope matter.</param>
        /// <returns>Blade widths.</returns>
        public Int32 LanesAcross(RoadCentreline Road)
        {
            return RoadPads.LanesAcross(Road, _Options, _Machine);
        }

        /// <summary>
        /// Maps where the middle of a road can go. At each place it tries a road in every direction, and asks whether
        /// the machine can drive straight on from there both ways and then turn round.
        /// </summary>
        /// <param name="Lanes">Blade widths across the road.</param>
        /// <param name="CellM">Size of a cell in metres.</param>
        /// <returns>The map.</returns>
        public RoadReachMap Reach(Int32 Lanes, Double CellM)
        {
            Int32 Width = (Int32)Math.Ceiling(_WidthM / CellM);
            Int32 Height = (Int32)Math.Ceiling(_HeightM / CellM);
            Double Half = Lanes * _Machine.Blade * Constants.HALF_SCALE;

            // With this much room all round, nothing the machine does there can reach the edge.
            Double Plenty = Half + _Machine.Lead + (2.0 * _Machine.Radius);
            RoadReach[] Cells = new RoadReach[Width * Height];
            Parallel.For(0, Height, Row =>
            {
                for (Int32 Column = 0; Column < Width; Column += 1)
                {
                    Double X = (Column + Constants.HALF_SCALE) * CellM;
                    Double Y = (Row + Constants.HALF_SCALE) * CellM;
                    if (_Room.ToEdge(X, Y) > 0.0)
                    {
                        Cells[(Row * Width) + Column] = (_Room.At(X, Y) > Plenty) ? RoadReach.AnyDirection : ReachAt(X, Y, Lanes);
                    }
                }
            });
            return new RoadReachMap
            {
                WestM = _OriginX,
                SouthM = _OriginY,
                CellM = CellM,
                Width = Width,
                Height = Height,
                Cells = Cells,
            };
        }

        /// <summary>Tries a road through one place in every direction.</summary>
        private RoadReach ReachAt(Double X, Double Y, Int32 Lanes)
        {
            Int32 Good = 0;
            for (Int32 D = 0; D < DIRECTIONS; D += 1)
            {
                Good += CanCross(new Pose(X, Y, D * Math.PI / DIRECTIONS), Lanes) ? 1 : 0;
            }

            return (Good == 0) ? RoadReach.Nowhere : (Good == DIRECTIONS) ? RoadReach.AnyDirection : RoadReach.SomeDirections;
        }

        /// <summary>True when every blade width can be driven off both ways.</summary>
        private Boolean CanCross(Pose Middle, Int32 Lanes)
        {
            (Double Sin, Double Cos) = Math.SinCos(Middle.Heading);
            for (Int32 K = 0; K < Lanes; K += 1)
            {
                Double Left = (K + Constants.HALF_SCALE - (Lanes * Constants.HALF_SCALE)) * _Machine.Blade;
                Pose Lane = new Pose(Middle.X - (Left * Sin), Middle.Y + (Left * Cos), Middle.Heading);
                if (!FieldLanes.CanLeave(Lane, _Machine, _Room) || !FieldLanes.CanLeave(Lane.Reversed, _Machine, _Room))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Checks one road from end to end.</summary>
        /// <param name="Road">The road, in project metres.</param>
        /// <returns>Stretches in order. Neighbours in one segment differ in whether they can be built.</returns>
        public List<RoadStretch> Check(RoadCentreline Road)
        {
            List<RoadStretch> Found = new List<RoadStretch>();
            Int32 Lanes = RoadPads.LanesAcross(Road, _Options, _Machine);
            Double Half = Lanes * _Machine.Blade * Constants.HALF_SCALE;
            for (Int32 V = 1; V < Road.Vertices.Count; V += 1)
            {
                Double Ax = Road.Vertices[V - 1].X - _OriginX;
                Double Ay = Road.Vertices[V - 1].Y - _OriginY;
                Double Bx = Road.Vertices[V].X - _OriginX;
                Double By = Road.Vertices[V].Y - _OriginY;
                Double Length = Geometry.Distance(Ax, Ay, Bx, By);
                if (Length < 0.1)
                {
                    continue;
                }

                Pose Along = new Pose(Ax, Ay, Math.Atan2(By - Ay, Bx - Ax));
                Int32 Stations = Math.Max(1, (Int32)Math.Ceiling(Length / FieldLanes.STATION));
                Boolean[] Built = new Boolean[Stations];
                Array.Fill(Built, true);
                for (Int32 K = 0; K < Lanes; K += 1)
                {
                    Double Left = ((K + Constants.HALF_SCALE) * _Machine.Blade) - Half;
                    MarkLane(new Pose(Ax - (Left * Math.Sin(Along.Heading)), Ay + (Left * Math.Cos(Along.Heading)), Along.Heading), Length / Stations, Built);
                }

                Int32 From = 0;
                for (Int32 S = 1; S <= Stations; S += 1)
                {
                    if ((S == Stations) || (Built[S] != Built[From]))
                    {
                        Found.Add(new RoadStretch(V - 1, From * Length / Stations, S * Length / Stations, Built[From]));
                        From = S;
                    }
                }
            }

            return Found;
        }

        /// <summary>Clears every station of one lane that the machine cannot be driven onto before, over, and off after.</summary>
        private void MarkLane(Pose Start, Double Station, Boolean[] Built)
        {
            Int32 S = 0;
            while (S < Built.Length)
            {
                Pose Here = Start.Ahead((S + Constants.HALF_SCALE) * Station);
                if (_Room.At(Here.X, Here.Y) < 0.0)
                {
                    Built[S] = false;
                    S += 1;
                    continue;
                }

                Int32 Stop = S;
                while (Stop < Built.Length)
                {
                    Pose Next = Start.Ahead((Stop + Constants.HALF_SCALE) * Station);
                    if (_Room.At(Next.X, Next.Y) < 0.0)
                    {
                        break;
                    }

                    Stop += 1;
                }

                Int32 On = S;
                while ((On < Stop) && !FieldLanes.CanLeave(Start.Ahead(On * Station).Reversed, _Machine, _Room))
                {
                    On += 1;
                }

                Int32 Off = Stop;
                while ((Off > On) && !FieldLanes.CanLeave(Start.Ahead(Off * Station), _Machine, _Room))
                {
                    Off -= 1;
                }

                for (Int32 K = S; K < Stop; K += 1)
                {
                    Built[K] &= (K >= On) && (K < Off);
                }

                S = Stop;
            }
        }
    }
}

namespace HaulBuilder
{
    /// <summary>A center pivot that stays in the field while it is leveled. The arm can be parked at any angle.</summary>
    public sealed class CenterPivot
    {
        /// <summary>Initializes a new instance of the <see cref="CenterPivot"/> class.</summary>
        /// <param name="X">Easting of the pivot point in project metres.</param>
        /// <param name="Y">Northing of the pivot point in project metres.</param>
        public CenterPivot(Double X, Double Y)
        {
            this.X = X;
            this.Y = Y;
        }

        /// <summary>Gets the easting of the pivot point.</summary>
        public Double X { get; }

        /// <summary>Gets the northing of the pivot point.</summary>
        public Double Y { get; }

        /// <summary>Gets or sets the length of the arm. Zero makes it as long as fits in the field.</summary>
        public Double ArmLengthFt { get; set; }

        /// <summary>Gets or sets the width of the arm, over its wheels.</summary>
        public Double ArmWidthFt { get; set; } = 14.0;

        /// <summary>Gets or sets the space to leave between the machine and the arm.</summary>
        public Double ClearanceFt { get; set; } = 25.0;

        /// <summary>Gets or sets the space to leave between the machine and the pivot point. The point never moves, so it needs less.</summary>
        public Double PointClearanceFt { get; set; } = 10.0;
    }

    /// <summary>Where the pivot arm is parked for a stretch of hauls.</summary>
    /// <param name="FirstHaul">First haul driven with the arm here, from 1.</param>
    /// <param name="LastHaul">Last haul driven with the arm here.</param>
    /// <param name="BearingDeg">Compass direction the arm points.</param>
    /// <param name="TurnDeg">How far to turn the arm to get here, clockwise when positive. Zero for the first place.</param>
    public readonly record struct PivotStop(Int32 FirstHaul, Int32 LastHaul, Double BearingDeg, Double TurnDeg);

    /// <summary>The pivot in field coordinates, for the planner.</summary>
    internal sealed class PivotArm
    {
        private readonly Double _HalfMachine;

        public PivotArm(CenterPivot Pivot, Ground Ground, Machine Machine, Double LongestM)
        {
            X = Pivot.X - Ground.OriginX;
            Y = Pivot.Y - Ground.OriginY;
            Double HalfArm = Pivot.ArmWidthFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            Length = (Pivot.ArmLengthFt > 0.0) ? Pivot.ArmLengthFt * Constants.FEET_TO_METERS : Math.Max(HalfArm, LongestM - HalfArm);
            _HalfMachine = Machine.HalfWidth;
            KeepAway = HalfArm + (Pivot.ClearanceFt * Constants.FEET_TO_METERS) + _HalfMachine;
            KeepFromPoint = (Pivot.PointClearanceFt * Constants.FEET_TO_METERS) + _HalfMachine;
        }

        public Double X { get; }

        public Double Y { get; }

        public Double Length { get; }

        /// <summary>Distance from the middle of the arm to the middle of the machine.</summary>
        public Double KeepAway { get; }

        /// <summary>Distance from the pivot point to the middle of the machine, wherever the arm is.</summary>
        public Double KeepFromPoint { get; }

        /// <summary>
        /// Metres of room beside the arm. Below zero the machine is too close.
        /// Behind the pivot point there is no arm, so there the machine only has to stay out of the strip the arm needs.
        /// </summary>
        public Double Room(Double AtX, Double AtY, Double BearingDeg)
        {
            (Double Sin, Double Cos) = Math.SinCos(BearingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN);
            Double Along = ((AtX - X) * Sin) + ((AtY - Y) * Cos);
            if (Along < 0.0)
            {
                Double Beside = Math.Abs(((AtX - X) * Cos) - ((AtY - Y) * Sin));
                Double Past = Math.Max(0.0, Beside - (KeepAway - _HalfMachine));
                return Math.Sqrt((Along * Along) + (Past * Past)) - _HalfMachine;
            }

            return Geometry.ToSegment(AtX, AtY, X, Y, X + (Length * Sin), Y + (Length * Cos)) - KeepAway;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Checks every guided route against the turning radius. An isolated join may
    /// change heading by eight degrees. Everywhere else the heading change is read
    /// over a window of one turning radius, and that curvature uses the 1.02 allowance.
    /// Tests throw. Designer warns.
    /// </summary>
    internal static class DrivabilityCheck
    {
        /// <summary>Distance between curvature samples, in metres.</summary>
        public const Double SAMPLE_SPACING_M = 0.5;

        /// <summary>
        /// A curve may be this much tighter than 1/R before it fails.
        /// Two percent covers sampling of a true minimum-radius arc.
        /// </summary>
        public const Double CURVATURE_ALLOWANCE = 1.02;

        /// <summary>
        /// Heading change, in radians, that still counts as the same tangent.
        /// Larger than one sample of a minimum-radius arc, so a smooth join passes.
        /// </summary>
        public const Double HEADING_JUMP_RAD = 8.0 * Math.PI / 180.0;

        /// <summary>
        /// When true, a failing route throws. Tests set this. Designer leaves it clear.
        /// </summary>
        public static Boolean ThrowOnViolation { get; set; }

        /// <summary>
        /// Samples every route and returns one issue per tight bend and per illegal join.
        /// </summary>
        /// <param name="Lifecycle">Guided segments, already tagged with a route number.</param>
        /// <param name="RadiusM">Minimum turning radius in metres. This is also the window.</param>
        /// <returns>Failing bends. Empty when every path is legal.</returns>
        internal static List<DrivabilityIssue> Check
            (
            LifecyclePlanner.Result Lifecycle,
            Double RadiusM
            )
        {
            return Inspect(Lifecycle, RadiusM).Issues;
        }

        /// <summary>
        /// Samples every route with the window rule and keeps the bends for the trace.
        /// </summary>
        /// <param name="Lifecycle">Guided segments, already tagged with a route number.</param>
        /// <param name="RadiusM">Minimum turning radius in metres. This is also the window.</param>
        /// <returns>The issues, the tightest window, and each bend.</returns>
        internal static CurveInspection Inspect
            (
            LifecyclePlanner.Result Lifecycle,
            Double RadiusM
            )
        {
            List<TightBend> Bends = new List<TightBend>();
            Double MinimumRadiusM = Double.PositiveInfinity;
            if ((Lifecycle == null) || (Lifecycle.Segments == null) || !(RadiusM > 0.0))
            {
                return new CurveInspection(new List<DrivabilityIssue>(), MinimumRadiusM, Bends);
            }

            Double PreviousHeading = Double.NaN;
            Boolean HaveHeading = false;
            LifecyclePlanner.Phase PreviousPhase = LifecyclePlanner.Phase.Start;
            foreach (LifecyclePlanner.Segment Segment in Lifecycle.Segments)
            {
                if ((Segment == null) || (Segment.RouteNumber <= 0))
                {
                    continue;
                }

                List<(Double X, Double Y)> Samples = Resample(Segment.Points);
                if (Samples.Count < 2)
                {
                    continue;
                }

                // A stub shorter than a tenth of a sample has no meaningful heading.
                if (LengthOf(Samples) < (SAMPLE_SPACING_M * 0.1))
                {
                    continue;
                }

                Int32 RouteNumber = Segment.RouteNumber;
                // The eight-degree allowance is only this join. A bend inside the
                // segment is judged by the window, not by each vertex.
                Double Arrival = ChordHeading(Samples, true);
                if (HaveHeading
                    && (Math.Abs(Wrap(Arrival - PreviousHeading)) > HEADING_JUMP_RAD))
                {
                    Bends.Add(TightBend.Join(
                        RouteNumber,
                        PreviousPhase,
                        Segment.Phase,
                        Math.Abs(Wrap(Arrival - PreviousHeading)),
                        Samples[0].X,
                        Samples[0].Y));
                }

                CollectWindowBends(
                    Samples,
                    RadiusM,
                    Segment.Phase,
                    RouteNumber,
                    Bends,
                    ref MinimumRadiusM);
                PreviousHeading = ChordHeading(Samples, false);
                PreviousPhase = Segment.Phase;
                HaveHeading = true;
            }

            Double Limit = CURVATURE_ALLOWANCE / RadiusM;
            List<DrivabilityIssue> Issues = new List<DrivabilityIssue>();
            foreach (TightBend Bend in Bends)
            {
                if (Bend.IsJoin)
                {
                    Issues.Add(Issue(
                        Bend.RouteNumber,
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "heading jumps {0:F0}° where {1} meets {2}.",
                            Bend.TurnRad * 180.0 / Math.PI,
                            Bend.PreviousPhase,
                            Bend.Phase)));
                    continue;
                }

                Issues.Add(Issue(
                    Bend.RouteNumber,
                    String.Format(
                        CultureInfo.InvariantCulture,
                        "curvature {0:F3}/m exceeds {1:F3}/m on {2}.",
                        Bend.Curvature,
                        Limit,
                        Bend.Phase)));
            }

            Issues.Sort((Left, Right) => Left.RouteNumber.CompareTo(Right.RouteNumber));
            return new CurveInspection(Issues, MinimumRadiusM, Bends);
        }

        /// <summary>
        /// True when the centreline is long enough to have a heading.
        /// A shorter stub is ignored, and the join is read across it.
        /// </summary>
        /// <param name="Points">Segment centreline.</param>
        /// <returns>False for a stub under a tenth of a sample.</returns>
        internal static Boolean IsLongEnough
            (
            List<(Double X, Double Y)>? Points
            )
        {
            if ((Points == null) || (Points.Count < 2))
            {
                return false;
            }

            return LengthOf(Resample(Points)) >= (SAMPLE_SPACING_M * 0.1);
        }

        /// <summary>
        /// Heading of about the first half metre, in radians anticlockwise from east.
        /// </summary>
        /// <param name="Points">Segment centreline. Must be long enough to sample.</param>
        /// <returns>Arrival heading in radians.</returns>
        internal static Double ArrivalRadians
            (
            List<(Double X, Double Y)> Points
            )
        {
            return ChordHeading(Resample(Points), true);
        }

        /// <summary>
        /// Heading of about the last half metre, in radians anticlockwise from east.
        /// </summary>
        /// <param name="Points">Segment centreline. Must be long enough to sample.</param>
        /// <returns>Departure heading in radians.</returns>
        internal static Double DepartureRadians
            (
            List<(Double X, Double Y)> Points
            )
        {
            return ChordHeading(Resample(Points), false);
        }

        /// <summary>
        /// True when two headings differ by more than the join allowance.
        /// </summary>
        /// <param name="PreviousDeparture">Heading the previous segment left on.</param>
        /// <param name="NextArrival">Heading the next segment arrives on.</param>
        /// <returns>True when the join is a heading jump.</returns>
        internal static Boolean HeadingJumpExceedsAllowance
            (
            Double PreviousDeparture,
            Double NextArrival
            )
        {
            return Math.Abs(Wrap(NextArrival - PreviousDeparture)) > HEADING_JUMP_RAD;
        }

        /// <summary>
        /// True when a centreline bends tighter than the turning radius allows.
        /// </summary>
        /// <param name="Points">Segment centreline.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <returns>False for a stub, a straight, or a legal arc.</returns>
        internal static Boolean CurvatureExceedsLimit
            (
            List<(Double X, Double Y)>? Points,
            Double RadiusM
            )
        {
            if (!IsLongEnough(Points) || !(RadiusM > 0.0))
            {
                return false;
            }

            List<TightBend> Bends = new List<TightBend>();
            Double MinimumRadiusM = Double.PositiveInfinity;
            CollectWindowBends(
                Resample(Points),
                RadiusM,
                LifecyclePlanner.Phase.Transit,
                0,
                Bends,
                ref MinimumRadiusM);
            return Bends.Count > 0;
        }

        /// <summary>Builds one route's warning.</summary>
        /// <param name="RouteNumber">1-based route.</param>
        /// <param name="Reason">What the sample found.</param>
        /// <returns>The issue.</returns>
        private static DrivabilityIssue Issue
            (
            Int32 RouteNumber,
            String Reason
            )
        {
            return new DrivabilityIssue(
                RouteNumber,
                String.Format(
                    CultureInfo.InvariantCulture,
                    "Route {0} is not drivable: {1}",
                    RouteNumber,
                    Reason));
        }

        /// <summary>
        /// Walks a polyline and emits a point about every half metre, keeping corners.
        /// </summary>
        /// <param name="Points">Segment centerline. May be null or short.</param>
        /// <returns>Samples in drive order.</returns>
        private static List<(Double X, Double Y)> Resample
            (
            List<(Double X, Double Y)> Points
            )
        {
            List<(Double X, Double Y)> Samples = new List<(Double X, Double Y)>();
            if ((Points == null) || (Points.Count == 0))
            {
                return Samples;
            }

            Samples.Add(Points[0]);
            Double Carry = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                (Double X, Double Y) From = Points[Index - 1];
                (Double X, Double Y) To = Points[Index];
                Double Length = Distance(From, To);
                if (!(Length > 1e-8))
                {
                    continue;
                }

                Double Travelled = Carry;
                while (Travelled + SAMPLE_SPACING_M <= Length)
                {
                    Travelled += SAMPLE_SPACING_M;
                    Double Portion = Travelled / Length;
                    Samples.Add((
                        From.X + ((To.X - From.X) * Portion),
                        From.Y + ((To.Y - From.Y) * Portion)));
                }

                Carry = Length - Travelled;
                // The vertex itself is a corner. Dropping it would hide a kink.
                (Double X, Double Y) Last = Samples[Samples.Count - 1];
                if (Distance(Last, To) > 1e-4)
                {
                    Samples.Add(To);
                }
            }

            return Samples;
        }

        /// <summary>
        /// Heading change over a sliding window of one turning radius.
        /// A shorter look is the short-chord artifact, so a window that does not
        /// fit is not a bend. Consecutive failing samples are one bend.
        /// </summary>
        /// <param name="Samples">Resampled centerline of one segment.</param>
        /// <param name="RadiusM">Window length and the tractor radius, in metres.</param>
        /// <param name="Phase">Lifecycle phase the samples belong to.</param>
        /// <param name="RouteNumber">1-based route.</param>
        /// <param name="Bends">Bends already found. This appends.</param>
        /// <param name="MinimumRadiusM">Tightest window so far, including legal curves.</param>
        private static void CollectWindowBends
            (
            List<(Double X, Double Y)> Samples,
            Double RadiusM,
            LifecyclePlanner.Phase Phase,
            Int32 RouteNumber,
            List<TightBend> Bends,
            ref Double MinimumRadiusM
            )
        {
            if ((Samples == null) || (Samples.Count < 2) || !(RadiusM > 0.0))
            {
                return;
            }

            Double Limit = CURVATURE_ALLOWANCE / RadiusM;
            Double[] Along = new Double[Samples.Count];
            for (Int32 Index = 1; Index < Samples.Count; Index += 1)
            {
                Along[Index] = Along[Index - 1] + Distance(Samples[Index - 1], Samples[Index]);
            }

            // The run stays open while failing samples are consecutive.
            TightBend Open = null;
            for (Int32 Index = 1; Index < Samples.Count; Index += 1)
            {
                Int32 Back = Index;
                while ((Back > 0) && ((Along[Index] - Along[Back]) < RadiusM))
                {
                    Back -= 1;
                }

                Double Span = Along[Index] - Along[Back];
                if ((Span + 1e-6 < RadiusM) || (Back < 1))
                {
                    continue;
                }

                // Direction at each end of the window. The change between them is
                // the turn the tractor makes over one radius of travel.
                Double Turn = Math.Abs(Wrap(
                    Heading(Samples[Index - 1], Samples[Index])
                    - Heading(Samples[Back - 1], Samples[Back])));
                if (Turn > 1e-4)
                {
                    Double Observed = Span / Turn;
                    if (Observed < MinimumRadiusM)
                    {
                        MinimumRadiusM = Observed;
                    }
                }

                Double Curvature = Turn / Span;
                if (Curvature > Limit)
                {
                    (Double X, Double Y) At = Samples[Index];
                    if (Open == null)
                    {
                        Open = TightBend.Window(
                            RouteNumber,
                            Phase,
                            Span / Math.Max(Turn, 1e-9),
                            Turn,
                            Curvature,
                            At.X,
                            At.Y);
                        Bends.Add(Open);
                    }
                    else
                    {
                        Open.KeepIfTighter(Span / Math.Max(Turn, 1e-9), Turn, Curvature, At.X, At.Y);
                    }
                }
                else
                {
                    Open = null;
                }
            }
        }

        /// <summary>
        /// Heading of about the first or last half metre. A shorter segment uses its whole length.
        /// </summary>
        /// <param name="Samples">Resampled centerline. At least two points.</param>
        /// <param name="FromStart">True for the arrival heading, false for the departure.</param>
        /// <returns>Heading in radians.</returns>
        private static Double ChordHeading
            (
            List<(Double X, Double Y)> Samples,
            Boolean FromStart
            )
        {
            Int32 Last = Samples.Count - 1;
            if (FromStart)
            {
                Double Run = 0.0;
                Int32 End = 1;
                while ((End < Last) && (Run < SAMPLE_SPACING_M))
                {
                    Run += Distance(Samples[End - 1], Samples[End]);
                    if (Run >= SAMPLE_SPACING_M)
                    {
                        break;
                    }

                    End += 1;
                }

                return Heading(Samples[0], Samples[End]);
            }

            Double Back = 0.0;
            Int32 Start = Last - 1;
            while ((Start > 0) && (Back < SAMPLE_SPACING_M))
            {
                Back += Distance(Samples[Start], Samples[Start + 1]);
                if (Back >= SAMPLE_SPACING_M)
                {
                    break;
                }

                Start -= 1;
            }

            return Heading(Samples[Start], Samples[Last]);
        }

        /// <summary>Length of a resampled centerline.</summary>
        /// <param name="Samples">Points in drive order.</param>
        /// <returns>Metres.</returns>
        private static Double LengthOf
            (
            List<(Double X, Double Y)> Samples
            )
        {
            Double Length = 0.0;
            for (Int32 Index = 1; Index < Samples.Count; Index += 1)
            {
                Length += Distance(Samples[Index - 1], Samples[Index]);
            }

            return Length;
        }

        /// <summary>Direction of travel, radians anticlockwise from east.</summary>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <returns>Heading in radians.</returns>
        private static Double Heading
            (
            (Double X, Double Y) From,
            (Double X, Double Y) To
            )
        {
            return Math.Atan2(To.Y - From.Y, To.X - From.X);
        }

        /// <summary>Straight distance.</summary>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <returns>Metres.</returns>
        private static Double Distance
            (
            (Double X, Double Y) From,
            (Double X, Double Y) To
            )
        {
            Double Dx = To.X - From.X;
            Double Dy = To.Y - From.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>Wraps a heading difference into minus pi to pi.</summary>
        /// <param name="Radians">Difference.</param>
        /// <returns>Wrapped difference.</returns>
        private static Double Wrap
            (
            Double Radians
            )
        {
            Double Turn = Radians;
            while (Turn > Math.PI)
            {
                Turn -= 2.0 * Math.PI;
            }

            while (Turn < -Math.PI)
            {
                Turn += 2.0 * Math.PI;
            }

            return Turn;
        }

        /// <summary>
        /// The window measurement for one lifecycle: the warnings, the tightest radius, and each bend.
        /// </summary>
        internal sealed class CurveInspection
        {
            /// <summary>
            /// Initializes one inspection.
            /// </summary>
            /// <param name="Issues">One warning per bend and per illegal join.</param>
            /// <param name="MinimumRadiusM">Tightest window, or positive infinity when nothing turned.</param>
            /// <param name="Bends">Bends in drive order.</param>
            internal CurveInspection
                (
                List<DrivabilityIssue> Issues,
                Double MinimumRadiusM,
                List<TightBend> Bends
                )
            {
                this.Issues = Issues;
                this.MinimumRadiusM = MinimumRadiusM;
                this.Bends = Bends;
            }

            /// <summary>Gets the warnings. The curve report uses this count.</summary>
            internal List<DrivabilityIssue> Issues { get; }

            /// <summary>Gets the tightest window radius, in metres.</summary>
            internal Double MinimumRadiusM { get; }

            /// <summary>Gets each bend, including illegal joins.</summary>
            internal List<TightBend> Bends { get; }
        }

        /// <summary>
        /// One tight bend, or one join past the eight-degree allowance.
        /// A bend is a run of consecutive windows, kept at its tightest sample.
        /// </summary>
        internal sealed class TightBend
        {
            /// <summary>
            /// Initializes one bend.
            /// </summary>
            /// <param name="RouteNumber">1-based route.</param>
            /// <param name="PreviousPhase">Phase before a join. The same phase for a window bend.</param>
            /// <param name="Phase">Phase the bend sits on.</param>
            /// <param name="RadiusM">Window radius, in metres. Zero for a join.</param>
            /// <param name="TurnRad">Heading change, in radians.</param>
            /// <param name="Curvature">Curvature, 1/metres. Zero for a join.</param>
            /// <param name="X">Easting of the sample.</param>
            /// <param name="Y">Northing of the sample.</param>
            /// <param name="IsJoin">True when this is an isolated join, not a window.</param>
            private TightBend
                (
                Int32 RouteNumber,
                LifecyclePlanner.Phase PreviousPhase,
                LifecyclePlanner.Phase Phase,
                Double RadiusM,
                Double TurnRad,
                Double Curvature,
                Double X,
                Double Y,
                Boolean IsJoin
                )
            {
                this.RouteNumber = RouteNumber;
                this.PreviousPhase = PreviousPhase;
                this.Phase = Phase;
                this.RadiusM = RadiusM;
                this.TurnRad = TurnRad;
                this.Curvature = Curvature;
                this.X = X;
                this.Y = Y;
                this.IsJoin = IsJoin;
            }

            /// <summary>Gets the 1-based route.</summary>
            internal Int32 RouteNumber { get; }

            /// <summary>Gets the phase before a join.</summary>
            internal LifecyclePlanner.Phase PreviousPhase { get; }

            /// <summary>Gets the phase the bend sits on.</summary>
            internal LifecyclePlanner.Phase Phase { get; }

            /// <summary>Gets the window radius at the tightest sample, in metres.</summary>
            internal Double RadiusM { get; private set; }

            /// <summary>Gets the heading change at that sample, in radians.</summary>
            internal Double TurnRad { get; private set; }

            /// <summary>Gets the curvature at that sample, in 1/metres.</summary>
            internal Double Curvature { get; private set; }

            /// <summary>Gets the easting of the sample.</summary>
            internal Double X { get; private set; }

            /// <summary>Gets the northing of the sample.</summary>
            internal Double Y { get; private set; }

            /// <summary>Gets whether this is an isolated join rather than a window bend.</summary>
            internal Boolean IsJoin { get; }

            /// <summary>Builds a window bend.</summary>
            /// <param name="RouteNumber">1-based route.</param>
            /// <param name="Phase">Phase the bend sits on.</param>
            /// <param name="RadiusM">Window radius, in metres.</param>
            /// <param name="TurnRad">Heading change, in radians.</param>
            /// <param name="Curvature">Curvature, 1/metres.</param>
            /// <param name="X">Easting.</param>
            /// <param name="Y">Northing.</param>
            /// <returns>The bend.</returns>
            internal static TightBend Window
                (
                Int32 RouteNumber,
                LifecyclePlanner.Phase Phase,
                Double RadiusM,
                Double TurnRad,
                Double Curvature,
                Double X,
                Double Y
                )
            {
                return new TightBend(
                    RouteNumber,
                    Phase,
                    Phase,
                    RadiusM,
                    TurnRad,
                    Curvature,
                    X,
                    Y,
                    false);
            }

            /// <summary>Builds an illegal isolated join.</summary>
            /// <param name="RouteNumber">1-based route.</param>
            /// <param name="PreviousPhase">Phase that arrived.</param>
            /// <param name="Phase">Phase that left.</param>
            /// <param name="TurnRad">Heading change, in radians.</param>
            /// <param name="X">Easting of the join.</param>
            /// <param name="Y">Northing of the join.</param>
            /// <returns>The join.</returns>
            internal static TightBend Join
                (
                Int32 RouteNumber,
                LifecyclePlanner.Phase PreviousPhase,
                LifecyclePlanner.Phase Phase,
                Double TurnRad,
                Double X,
                Double Y
                )
            {
                return new TightBend(
                    RouteNumber,
                    PreviousPhase,
                    Phase,
                    0.0,
                    TurnRad,
                    0.0,
                    X,
                    Y,
                    true);
            }

            /// <summary>
            /// Keeps this sample when it is tighter than the one already stored.
            /// Consecutive windows of one bend share the record.
            /// </summary>
            /// <param name="RadiusM">Window radius, in metres.</param>
            /// <param name="TurnRad">Heading change, in radians.</param>
            /// <param name="Curvature">Curvature, 1/metres.</param>
            /// <param name="X">Easting.</param>
            /// <param name="Y">Northing.</param>
            internal void KeepIfTighter
                (
                Double RadiusM,
                Double TurnRad,
                Double Curvature,
                Double X,
                Double Y
                )
            {
                if (RadiusM < this.RadiusM)
                {
                    this.RadiusM = RadiusM;
                    this.TurnRad = TurnRad;
                    this.Curvature = Curvature;
                    this.X = X;
                    this.Y = Y;
                }
            }
        }
    }
}

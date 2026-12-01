using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Checks every guided route against the turning radius. The path is sampled
    /// every half metre. A curve tighter than the radius, or a heading that
    /// jumps where two segments meet, fails the route. Tests throw. Designer warns.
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
        /// Samples every route and returns one issue per route that is not drivable.
        /// </summary>
        /// <param name="Lifecycle">Guided segments, already tagged with a route number.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <returns>Failing routes. Empty when every path is legal.</returns>
        internal static List<DrivabilityIssue> Check
            (
            LifecyclePlanner.Result Lifecycle,
            Double RadiusM
            )
        {
            List<DrivabilityIssue> Issues = new List<DrivabilityIssue>();
            if ((Lifecycle == null) || (Lifecycle.Segments == null) || !(RadiusM > 0.0))
            {
                return Issues;
            }

            Double Limit = CURVATURE_ALLOWANCE / RadiusM;
            HashSet<Int32> Failed = new HashSet<Int32>();
            Double PreviousHeading = Double.NaN;
            Boolean HaveHeading = false;
            LifecyclePlanner.Phase PreviousPhase = LifecyclePlanner.Phase.Start;
            foreach (LifecyclePlanner.Segment Segment in Lifecycle.Segments)
            {
                if (Segment.RouteNumber <= 0)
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
                // Headings are read over about one sample, so a short stub at a
                // tangent join is not mistaken for a jump. The join is checked
                // across route boundaries too: the next route's inbound path
                // has to leave on the heading the previous route arrived on.
                Double Arrival = ChordHeading(Samples, true);
                if (!Failed.Contains(RouteNumber)
                    && HaveHeading
                    && (Math.Abs(Wrap(Arrival - PreviousHeading)) > HEADING_JUMP_RAD))
                {
                    Failed.Add(RouteNumber);
                    Issues.Add(Issue(
                        RouteNumber,
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "heading jumps {0:F0}° where {1} meets {2}.",
                            Math.Abs(Wrap(Arrival - PreviousHeading)) * 180.0 / Math.PI,
                            PreviousPhase,
                            Segment.Phase)));
                }

                if (!Failed.Contains(RouteNumber))
                {
                    String TooTight = CurvatureAlong(Samples, Limit, Segment.Phase);
                    if (TooTight != null)
                    {
                        Failed.Add(RouteNumber);
                        Issues.Add(Issue(RouteNumber, TooTight));
                    }
                }

                PreviousHeading = ChordHeading(Samples, false);
                PreviousPhase = Segment.Phase;
                HaveHeading = true;
            }

            Issues.Sort((Left, Right) => Left.RouteNumber.CompareTo(Right.RouteNumber));
            return Issues;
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

            Double Limit = CURVATURE_ALLOWANCE / RadiusM;
            return CurvatureAlong(Resample(Points), Limit, LifecyclePlanner.Phase.Transit) != null;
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
        /// Curvature from headings about half a metre either side of each sample.
        /// A short chord between dense points is not the step, or a smooth arc fails.
        /// </summary>
        /// <param name="Samples">Resampled centerline.</param>
        /// <param name="CurvatureLimit">Maximum curvature, 1/metres.</param>
        /// <param name="Phase">Lifecycle phase the samples belong to.</param>
        /// <returns>A failure phrase, or null.</returns>
        private static String CurvatureAlong
            (
            List<(Double X, Double Y)> Samples,
            Double CurvatureLimit,
            LifecyclePlanner.Phase Phase
            )
        {
            Double[] Along = new Double[Samples.Count];
            for (Int32 Index = 1; Index < Samples.Count; Index += 1)
            {
                Along[Index] = Along[Index - 1] + Distance(Samples[Index - 1], Samples[Index]);
            }

            // Both looks have to be a full sample. A shorter side at the start of
            // an arc measures the chord change against too little distance.
            Double Least = SAMPLE_SPACING_M;
            for (Int32 Index = 1; Index < Samples.Count - 1; Index += 1)
            {
                Int32 Back = Index;
                while ((Back > 0) && ((Along[Index] - Along[Back]) < SAMPLE_SPACING_M))
                {
                    Back -= 1;
                }

                Int32 Forward = Index;
                while ((Forward < Samples.Count - 1) && ((Along[Forward] - Along[Index]) < SAMPLE_SPACING_M))
                {
                    Forward += 1;
                }

                Double BackDist = Along[Index] - Along[Back];
                Double ForwardDist = Along[Forward] - Along[Index];
                // The ends of a segment are judged by the join. A half-metre look needs room.
                if ((BackDist < Least) || (ForwardDist < Least))
                {
                    continue;
                }

                // The heading change between two chords of a circular arc is the
                // turn across both of them. Dividing by the shorter one reports
                // a curve tighter than the machine is actually driving.
                Double Turn = Math.Abs(Wrap(
                    Heading(Samples[Index], Samples[Forward]) - Heading(Samples[Back], Samples[Index])));
                Double Step = (BackDist + ForwardDist) * Constants.HALF_SCALE;
                Double Curvature = Turn / Step;
                if (Curvature > CurvatureLimit)
                {
                    return String.Format(
                        CultureInfo.InvariantCulture,
                        "curvature {0:F3}/m exceeds {1:F3}/m on {2}.",
                        Curvature,
                        CurvatureLimit,
                        Phase);
                }
            }

            return null;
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
    }
}

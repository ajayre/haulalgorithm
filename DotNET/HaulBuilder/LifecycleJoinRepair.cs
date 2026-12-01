using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Rebuilds blade-up joins so each one leaves on the heading already held
    /// and arrives on the next lineup or work heading.
    /// Work ends and lineup lengths stay where the planner put them.
    /// A haul's cells are not touched.
    /// </summary>
    internal static class LifecycleJoinRepair
    {
        /// <summary>How many bad joins one lifecycle may rebuild. Shop 2 is a few hundred.</summary>
        private const Int32 MAX_REPAIRS = 4000;

        /// <summary>
        /// Copies a lifecycle so a second repair can refuse curves that leave the field.
        /// Point lists are copied. The source segments are not shared.
        /// </summary>
        /// <param name="Source">Segments in drive order.</param>
        /// <returns>The copy.</returns>
        internal static List<LifecyclePlanner.Segment> CloneSegments
            (
            List<LifecyclePlanner.Segment> Source
            )
        {
            List<LifecyclePlanner.Segment> Copy = new List<LifecyclePlanner.Segment>(Source.Count);
            for (Int32 Index = 0; Index < Source.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Source[Index];
                List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>(Segment.Points);
                LifecyclePlanner.Segment Cloned = new LifecyclePlanner.Segment(
                    Segment.Phase,
                    Segment.BladeDown,
                    Points,
                    Segment.Loaded);
                Cloned.RouteNumber = Segment.RouteNumber;
                Copy.Add(Cloned);
            }

            return Copy;
        }

        /// <summary>
        /// Replaces undrivable blade-up joins with a tangent connector.
        /// Segments that are already within the join allowance are left alone.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order. Updated in place.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <param name="Field">Field the connector must stay inside when leaving is not allowed.</param>
        internal static void Apply
            (
            List<LifecyclePlanner.Segment> Segments,
            Double RadiusM,
            Grid Field
            )
        {
            if ((Segments == null) || (Segments.Count < 2) || !(RadiusM > 0.0) || (Field == null))
            {
                return;
            }

            // A join that cannot be made tangent is remembered so the scan does not retry it.
            HashSet<String> Failed = new HashSet<String>();
            String? PreviousKey = null;
            Int32 Repairs = 0;
            while (Repairs < MAX_REPAIRS)
            {
                JoinSpan? Span = FindFirstBadJoin(Segments, RadiusM, Failed);
                if (!Span.HasValue)
                {
                    return;
                }

                String Key = Span.Value.Key;
                if (String.Equals(Key, PreviousKey, StringComparison.Ordinal))
                {
                    // The rebuild did not clear this join. Leave it for the warning list.
                    Failed.Add(Key);
                    PreviousKey = null;
                    continue;
                }

                PreviousKey = Key;
                if (!TryRepair(Segments, Span.Value, RadiusM, Field))
                {
                    Failed.Add(Key);
                    continue;
                }

                Repairs += 1;
            }
        }

        /// <summary>
        /// One undrivable gap between two sampled segments the check will compare.
        /// </summary>
        private readonly struct JoinSpan
        {
            /// <summary>Initializes the gap.</summary>
            /// <param name="Left">Index of the segment the machine is already on.</param>
            /// <param name="Right">Index of the segment it must meet.</param>
            /// <param name="Key">Stable identity so a failed gap is not retried.</param>
            public JoinSpan
                (
                Int32 Left,
                Int32 Right,
                String Key
                )
            {
                this.Left = Left;
                this.Right = Right;
                this.Key = Key;
            }

            /// <summary>Gets the segment index the join leaves.</summary>
            public Int32 Left { get; }

            /// <summary>Gets the segment index the join arrives on.</summary>
            public Int32 Right { get; }

            /// <summary>Gets the identity of this gap.</summary>
            public String Key { get; }
        }

        /// <summary>
        /// Finds the first sampled pair that jumps, or the first connector that is too tight.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="Failed">Gaps already left alone.</param>
        /// <returns>The gap, or null when every remaining join is legal.</returns>
        private static JoinSpan? FindFirstBadJoin
            (
            List<LifecyclePlanner.Segment> Segments,
            Double RadiusM,
            HashSet<String> Failed
            )
        {
            List<Int32> Visible = new List<Int32>();
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                if (DrivabilityCheck.IsLongEnough(Segments[Index].Points))
                {
                    Visible.Add(Index);
                }
            }

            for (Int32 Pair = 1; Pair < Visible.Count; Pair += 1)
            {
                Int32 Left = Visible[Pair - 1];
                Int32 Right = Visible[Pair];
                Boolean Jump = DrivabilityCheck.HeadingJumpExceedsAllowance(
                    DrivabilityCheck.DepartureRadians(Segments[Left].Points),
                    DrivabilityCheck.ArrivalRadians(Segments[Right].Points));
                Boolean Tight = false;
                if (!Jump)
                {
                    // A connector can meet its neighbours and still fold tighter than the radius.
                    for (Int32 Between = Left + 1; Between <= Right; Between += 1)
                    {
                        if (!IsConnector(Segments[Between].Phase))
                        {
                            continue;
                        }

                        if (DrivabilityCheck.CurvatureExceedsLimit(Segments[Between].Points, RadiusM))
                        {
                            Tight = true;
                            break;
                        }
                    }
                }

                if (!Jump && !Tight)
                {
                    continue;
                }

                JoinSpan Span = WidenToAnchors(Segments, Left, Right);
                if (Failed.Contains(Span.Key))
                {
                    continue;
                }

                return Span;
            }

            return null;
        }

        /// <summary>
        /// Grows a bad pair out through blade-up connectors to the work or lineup on each side.
        /// Those anchors stay. Only the connector between them is rebuilt.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order.</param>
        /// <param name="Left">Left sampled segment.</param>
        /// <param name="Right">Right sampled segment.</param>
        /// <returns>The anchor-to-anchor gap.</returns>
        private static JoinSpan WidenToAnchors
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Left,
            Int32 Right
            )
        {
            // A stub has no heading. The check reads across it, so the anchor is the
            // nearest lineup or work that is long enough to have one.
            Int32 AnchorLeft = Left;
            while ((AnchorLeft > 0) && !IsAnchor(Segments[AnchorLeft]))
            {
                AnchorLeft -= 1;
            }

            Int32 AnchorRight = Right;
            while ((AnchorRight + 1 < Segments.Count) && !IsAnchor(Segments[AnchorRight]))
            {
                AnchorRight += 1;
            }

            return new JoinSpan(AnchorLeft, AnchorRight, GapKey(Segments, AnchorLeft, AnchorRight));
        }

        /// <summary>Identity of a gap from the anchor ends, so an index shift does not look like a new gap.</summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Left">Left anchor index.</param>
        /// <param name="Right">Right anchor index.</param>
        /// <returns>The key.</returns>
        private static String GapKey
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Left,
            Int32 Right
            )
        {
            List<(Double X, Double Y)> LeftPoints = Segments[Left].Points;
            List<(Double X, Double Y)> RightPoints = Segments[Right].Points;
            (Double X, Double Y) From = LeftPoints[LeftPoints.Count - 1];
            (Double X, Double Y) To = RightPoints[0];
            return String.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1:F3},{2:F3}->{3}:{4:F3},{5:F3}",
                Segments[Left].Phase,
                From.X,
                From.Y,
                Segments[Right].Phase,
                To.X,
                To.Y);
        }

        /// <summary>
        /// Rebuilds the blade-up gap so it is tangent at both anchors.
        /// A lineup or a work segment in the gap is not removed.
        /// </summary>
        /// <param name="Segments">Lifecycle. Updated when a legal path exists.</param>
        /// <param name="Span">Anchor-to-anchor gap.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="Field">Field mask.</param>
        /// <returns>False when no tangent in-field path exists. The gap is unchanged.</returns>
        private static Boolean TryRepair
            (
            List<LifecyclePlanner.Segment> Segments,
            JoinSpan Span,
            Double RadiusM,
            Grid Field
            )
        {
            if ((Span.Right <= Span.Left) || !IsAnchor(Segments[Span.Left]))
            {
                return false;
            }

            if (!IsAnchor(Segments[Span.Right]))
            {
                return false;
            }

            // A real lineup or cut sitting inside the gap is the anchor the machine has to meet.
            // Rebuilding across it would move that end.
            for (Int32 Index = Span.Left + 1; Index < Span.Right; Index += 1)
            {
                if (IsAnchor(Segments[Index]))
                {
                    return false;
                }
            }

            List<(Double X, Double Y)> LeftPoints = Segments[Span.Left].Points;
            List<(Double X, Double Y)> RightPoints = Segments[Span.Right].Points;
            if (!DrivabilityCheck.IsLongEnough(LeftPoints) || !DrivabilityCheck.IsLongEnough(RightPoints))
            {
                return false;
            }

            (Double X, Double Y) Start = LeftPoints[LeftPoints.Count - 1];
            (Double X, Double Y) End = RightPoints[0];
            Double StartHeading = DrivabilityCheck.DepartureRadians(LeftPoints);
            Double EndHeading = DrivabilityCheck.ArrivalRadians(RightPoints);
            DubinsConnector.Pose StartPose = new DubinsConnector.Pose(Start.X, Start.Y, StartHeading);
            DubinsConnector.Pose EndPose = new DubinsConnector.Pose(End.X, End.Y, EndHeading);
            Boolean AllowLeave = GuidanceOptions.LeaveFieldAllowed;
            List<(Double X, Double Y)>? Path = BuildTangentPath(
                StartPose,
                EndPose,
                RadiusM,
                Field,
                AllowLeave);
            if ((Path == null) || (Path.Count < 2))
            {
                return false;
            }

            // The anchors keep their end points, so the connector meets them exactly.
            // The field decision was made while choosing the curve. A tangent curve
            // that had to leave the mask is still a legal join; a kink is not.
            Path[0] = Start;
            Path[Path.Count - 1] = End;
            if (!PathIsDrivable(Path, StartHeading, EndHeading, RadiusM, Field, true))
            {
                return false;
            }

            LifecyclePlanner.Phase Phase = ChoosePhase(Segments, Span);
            Int32 RouteNumber = Phase == LifecyclePlanner.Phase.TransitToNextCut
                ? Segments[Span.Right].RouteNumber
                : Segments[Span.Left].RouteNumber;
            Boolean Loaded = false;
            for (Int32 Index = Span.Left + 1; Index < Span.Right; Index += 1)
            {
                if (IsConnector(Segments[Index].Phase))
                {
                    Loaded = Segments[Index].Loaded;
                    break;
                }
            }

            // A transit that follows a cut is still carrying, or still loading, the bowl.
            if (Phase == LifecyclePlanner.Phase.Transit)
            {
                Loaded = Loaded || Segments[Span.Left].Loaded;
            }

            LifecyclePlanner.Segment Rebuilt = new LifecyclePlanner.Segment(Phase, false, Path);
            Rebuilt.RouteNumber = RouteNumber;
            Rebuilt.Loaded = Loaded;
            Int32 Remove = Span.Right - Span.Left - 1;
            if (Remove > 0)
            {
                Segments.RemoveRange(Span.Left + 1, Remove);
            }

            Segments.Insert(Span.Left + 1, Rebuilt);
            LeaveFieldMeasure.NoteConnector(Field, Path, RouteNumber, Phase);
            return true;
        }

        /// <summary>
        /// Picks the phase the rebuilt connector keeps.
        /// A grade reversal stays a turnaround. A join onto the next cut stays a return.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Span">Gap being rebuilt.</param>
        /// <returns>The phase of the new segment.</returns>
        private static LifecyclePlanner.Phase ChoosePhase
            (
            List<LifecyclePlanner.Segment> Segments,
            JoinSpan Span
            )
        {
            Boolean SawTurn = false;
            Boolean SawReturn = false;
            Boolean SawTransit = false;
            for (Int32 Index = Span.Left + 1; Index < Span.Right; Index += 1)
            {
                LifecyclePlanner.Phase Existing = Segments[Index].Phase;
                if (Existing == LifecyclePlanner.Phase.TurnToGrade)
                {
                    SawTurn = true;
                }
                else if (Existing == LifecyclePlanner.Phase.TransitToNextCut)
                {
                    SawReturn = true;
                }
                else if (Existing == LifecyclePlanner.Phase.Transit)
                {
                    SawTransit = true;
                }
            }

            if (SawTurn)
            {
                return LifecyclePlanner.Phase.TurnToGrade;
            }

            if (SawReturn)
            {
                return LifecyclePlanner.Phase.TransitToNextCut;
            }

            if (SawTransit)
            {
                return LifecyclePlanner.Phase.Transit;
            }

            LifecyclePlanner.Phase Next = Segments[Span.Right].Phase;
            LifecyclePlanner.Phase Previous = Segments[Span.Left].Phase;
            // The grade lineup is the reverse of the fill. The missing piece is the turnaround.
            if ((Next == LifecyclePlanner.Phase.LineupGrade)
                || (Next == LifecyclePlanner.Phase.Grade)
                || (Previous == LifecyclePlanner.Phase.ExitFill)
                || (Previous == LifecyclePlanner.Phase.Fill))
            {
                if ((Next == LifecyclePlanner.Phase.LineupGrade) || (Next == LifecyclePlanner.Phase.Grade))
                {
                    return LifecyclePlanner.Phase.TurnToGrade;
                }
            }

            // Another cut on this same haul is still the load. The return is the join onto the next haul.
            if ((Next == LifecyclePlanner.Phase.LineupCut) || (Next == LifecyclePlanner.Phase.Cut))
            {
                if (Segments[Span.Right].RouteNumber != Segments[Span.Left].RouteNumber)
                {
                    return LifecyclePlanner.Phase.TransitToNextCut;
                }

                return LifecyclePlanner.Phase.Transit;
            }

            return LifecyclePlanner.Phase.Transit;
        }

        /// <summary>
        /// Shortest tangent connector.
        /// A compact arc is preferred: a Dubins word loops when the next lineup
        /// sits beside the pose the machine already holds. A word the field
        /// rejects is still kept when it is tangent. The machine can drive that
        /// curve, and a heading kink is not a legal join. Work ends stay put.
        /// </summary>
        /// <param name="Start">Pose the previous segment left on.</param>
        /// <param name="End">Pose of the next lineup or work, on that segment's heading.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="Field">Field mask.</param>
        /// <param name="AllowLeave">True when a centreline may leave the mask on the first choice.</param>
        /// <returns>The centreline, or null when no tangent path exists.</returns>
        private static List<(Double X, Double Y)>? BuildTangentPath
            (
            DubinsConnector.Pose Start,
            DubinsConnector.Pose End,
            Double RadiusM,
            Grid Field,
            Boolean AllowLeave
            )
        {
            List<(Double X, Double Y)>? Best = null;
            Double BestLength = Double.PositiveInfinity;
            Consider(
                CompactArc(Start, End, RadiusM, Field),
                Start,
                End,
                RadiusM,
                Field,
                AllowLeave,
                ref Best,
                ref BestLength);

            // The six words, then a lead of about one radius. When every in-field
            // word was rejected, the shortest word is still used so the connector
            // arrives on the lineup heading instead of meeting it at an angle.
            Func<Double, Double, Boolean> Inside = (X, Y) => Field.ContainsWorldXy(X, Y);
            DubinsConnector.Path Connected = DubinsConnector.Connect(Start, End, RadiusM, Inside);
            if (!Connected.Outside)
            {
                Consider(
                    SampleWord(Connected, Start, End, RadiusM),
                    Start,
                    End,
                    RadiusM,
                    Field,
                    AllowLeave,
                    ref Best,
                    ref BestLength);
            }
            else if ((Best == null) && !LeaveFieldMeasure.RejectsOutsidePaths)
            {
                // No in-field tangent curve. The shortest word is kept even when it leaves the mask.
                Consider(
                    SampleWord(Connected, Start, End, RadiusM),
                    Start,
                    End,
                    RadiusM,
                    Field,
                    true,
                    ref Best,
                    ref BestLength);
            }

            return Best;
        }

        /// <summary>
        /// Keeps a candidate when it is tangent and shorter than the best.
        /// An in-field curve wins over a longer one. A curve that leaves is
        /// kept only when nothing inside was tangent.
        /// </summary>
        /// <param name="Points">Candidate centreline. Null when there is no curve.</param>
        /// <param name="Start">Required start pose.</param>
        /// <param name="End">Required end pose.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="Field">Field mask.</param>
        /// <param name="AllowLeave">True when points outside the mask are allowed.</param>
        /// <param name="Best">Best centreline so far.</param>
        /// <param name="BestLength">Length of <paramref name="Best"/>.</param>
        private static void Consider
            (
            List<(Double X, Double Y)>? Points,
            DubinsConnector.Pose Start,
            DubinsConnector.Pose End,
            Double RadiusM,
            Grid Field,
            Boolean AllowLeave,
            ref List<(Double X, Double Y)>? Best,
            ref Double BestLength
            )
        {
            if ((Points == null) || (Points.Count < 2))
            {
                return;
            }

            Points[0] = (Start.X, Start.Y);
            Points[Points.Count - 1] = (End.X, End.Y);
            if (!PathIsDrivable(Points, Start.HeadingRad, End.HeadingRad, RadiusM, Field, AllowLeave))
            {
                return;
            }

            Double Length = PolylineLength(Points);
            if (Length + 1e-6 < BestLength)
            {
                Best = Points;
                BestLength = Length;
            }
        }

        /// <summary>
        /// Compact arc from the transit planner. It leaves on the start heading
        /// and is kept only when it also arrives on the end heading.
        /// Manual alignment is not used: that is the kink this repair replaces.
        /// </summary>
        /// <param name="Start">Start pose, radians anticlockwise from east.</param>
        /// <param name="End">End pose, same convention.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="Field">Field mask.</param>
        /// <returns>The centreline, or null when no compact arc exists.</returns>
        private static List<(Double X, Double Y)>? CompactArc
            (
            DubinsConnector.Pose Start,
            DubinsConnector.Pose End,
            Double RadiusM,
            Grid Field
            )
        {
            ConnectorPlanner.Pose From = new ConnectorPlanner.Pose(
                Start.X,
                Start.Y,
                CompassDegrees(Start.HeadingRad));
            ConnectorPlanner.Pose To = new ConnectorPlanner.Pose(
                End.X,
                End.Y,
                CompassDegrees(End.HeadingRad));
            TransitPlanner.Result Compact = TransitPlanner.Connect(
                From,
                To,
                RadiusM,
                DrivabilityCheck.SAMPLE_SPACING_M,
                Field,
                AllowManualAssist: false);
            if (!Compact.Success || (Compact.Points == null) || (Compact.Points.Count < 2))
            {
                return null;
            }

            return new List<(Double X, Double Y)>(Compact.Points);
        }

        /// <summary>
        /// Samples a Dubins word onto the spacing the drivability check uses.
        /// An empty join is the straight between the two anchors.
        /// </summary>
        /// <param name="Word">Chosen word.</param>
        /// <param name="Start">Start pose.</param>
        /// <param name="End">End pose.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <returns>The centreline, or null when the word has no pieces and the poses differ.</returns>
        private static List<(Double X, Double Y)>? SampleWord
            (
            DubinsConnector.Path Word,
            DubinsConnector.Pose Start,
            DubinsConnector.Pose End,
            Double RadiusM
            )
        {
            if ((Word.Pieces == null) || (Word.Pieces.Count == 0))
            {
                if (!DubinsConnector.IsEmptyJoin(Start, End))
                {
                    return null;
                }

                return new List<(Double X, Double Y)>
                {
                    (Start.X, Start.Y),
                    (End.X, End.Y),
                };
            }

            List<DubinsConnector.Pose> Samples = DubinsConnector.Sample(
                Start,
                Word.Pieces,
                DrivabilityCheck.SAMPLE_SPACING_M,
                RadiusM,
                End);
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>(Samples.Count);
            foreach (DubinsConnector.Pose Sample in Samples)
            {
                Points.Add((Sample.X, Sample.Y));
            }

            return Points;
        }

        /// <summary>
        /// Compass degrees clockwise from north, for the transit planner.
        /// The drivability headings are radians anticlockwise from east.
        /// </summary>
        /// <param name="MathRadians">Heading anticlockwise from east.</param>
        /// <returns>Compass degrees in [0, 360).</returns>
        private static Double CompassDegrees
            (
            Double MathRadians
            )
        {
            Double Degrees = 90.0 - (MathRadians * 180.0 / Math.PI);
            Degrees %= 360.0;
            if (Degrees < 0.0)
            {
                Degrees += 360.0;
            }

            return Degrees;
        }

        /// <summary>
        /// True when the rebuilt centreline passes the same checks as a published route.
        /// </summary>
        /// <param name="Points">Centreline, start to end.</param>
        /// <param name="StartHeading">Heading the previous segment left on.</param>
        /// <param name="EndHeading">Heading the next segment arrives on.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="Field">Field mask.</param>
        /// <param name="AllowLeave">True when outside points are allowed.</param>
        /// <returns>False when the path would still be a warning.</returns>
        private static Boolean PathIsDrivable
            (
            List<(Double X, Double Y)> Points,
            Double StartHeading,
            Double EndHeading,
            Double RadiusM,
            Grid Field,
            Boolean AllowLeave
            )
        {
            if (!DrivabilityCheck.IsLongEnough(Points))
            {
                return false;
            }

            if (!AllowLeave)
            {
                foreach ((Double X, Double Y) Point in Points)
                {
                    if (!Field.ContainsWorldXy(Point.X, Point.Y))
                    {
                        return false;
                    }
                }
            }

            if (DrivabilityCheck.CurvatureExceedsLimit(Points, RadiusM))
            {
                return false;
            }

            if (DrivabilityCheck.HeadingJumpExceedsAllowance(
                StartHeading,
                DrivabilityCheck.ArrivalRadians(Points)))
            {
                return false;
            }

            if (DrivabilityCheck.HeadingJumpExceedsAllowance(
                DrivabilityCheck.DepartureRadians(Points),
                EndHeading))
            {
                return false;
            }

            return true;
        }

        /// <summary>Centreline length.</summary>
        /// <param name="Points">Points in drive order.</param>
        /// <returns>Metres.</returns>
        private static Double PolylineLength
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double Length = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Length += Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }

            return Length;
        }

        /// <summary>
        /// True for a lineup or a work segment long enough to have a heading.
        /// A shorter stub is not an anchor: the check reads the join across it.
        /// </summary>
        /// <param name="Segment">Lifecycle segment.</param>
        /// <returns>True when the segment stays and supplies a heading.</returns>
        private static Boolean IsAnchor
            (
            LifecyclePlanner.Segment Segment
            )
        {
            return !IsConnector(Segment.Phase)
                && DrivabilityCheck.IsLongEnough(Segment.Points);
        }

        /// <summary>
        /// True for a blade-up connector the repair may replace.
        /// Lineups, exits, and blade-down work are anchors and stay put.
        /// </summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>True for transit, return, turnaround, and operator alignment.</returns>
        private static Boolean IsConnector
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return (Phase == LifecyclePlanner.Phase.Transit)
                || (Phase == LifecyclePlanner.Phase.TransitToNextCut)
                || (Phase == LifecyclePlanner.Phase.TurnToGrade)
                || (Phase == LifecyclePlanner.Phase.ManualAssist);
        }
    }
}

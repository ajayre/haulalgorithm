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
        /// Shortest exit that still has its own heading.
        /// A shorter stub is skipped by the drivability check, so the join is read on the work.
        /// </summary>
        private const Double MIN_SHORT_EXIT_M = 0.2;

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

            // No exit straight leaves the turn on the work. Put a short one back only where that meets at an angle.
            KeepShortExits(Segments, RadiusM, Field);

            // A join that cannot be made tangent is remembered so the scan does not retry it.
            HashSet<String> Failed = new HashSet<String>();
            // A repair changes one connector. The other segments keep the shape already measured.
            Dictionary<LifecyclePlanner.Segment, SegmentShape> Shapes =
                new Dictionary<LifecyclePlanner.Segment, SegmentShape>(ReferenceEqualityComparer.Instance);
            String? PreviousKey = null;
            Int32 Repairs = 0;
            while (Repairs < MAX_REPAIRS)
            {
                JoinSpan? Span = FindFirstBadJoin(Segments, RadiusM, Failed, Shapes);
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
        /// Takes whole hauls out of the lifecycle, rejoins the path across each gap, and renumbers the hauls that stay.
        /// The starting pose is kept. A gap with no drivable curve is left for the stitch repair and the warning list.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order. Updated in place.</param>
        /// <param name="Removed">1-based haul numbers to take out, ascending.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <param name="Field">Field mask.</param>
        internal static void RemoveHauls
            (
            List<LifecyclePlanner.Segment> Segments,
            IReadOnlyList<Int32> Removed,
            Double RadiusM,
            Grid Field
            )
        {
            // The last haul goes first, so the numbers still to be removed do not move.
            for (Int32 Item = Removed.Count - 1; Item >= 0; Item -= 1)
            {
                Int32 Number = Removed[Item];
                Int32 First = Segments.FindIndex(Segment =>
                    (Segment.RouteNumber == Number) && (Segment.Phase != LifecyclePlanner.Phase.Start));
                Segments.RemoveAll(Segment =>
                    (Segment.RouteNumber == Number) && (Segment.Phase != LifecyclePlanner.Phase.Start));
                foreach (LifecyclePlanner.Segment Segment in Segments)
                {
                    if (Segment.RouteNumber > Number)
                    {
                        Segment.RouteNumber -= 1;
                    }
                }

                if ((First > 0) && (First < Segments.Count))
                {
                    TryRepair(Segments, WidenToAnchors(Segments, First - 1, First), RadiusM, Field);
                }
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

        /// <summary>What the join scan reads from one segment.</summary>
        private readonly struct SegmentShape
        {
            public Boolean LongEnough { get; init; }

            public Double Arrival { get; init; }

            public Double Departure { get; init; }

            public Boolean Tight { get; init; }
        }

        /// <summary>Measures a segment once.</summary>
        /// <param name="Segment">Segment on the route.</param>
        /// <param name="RadiusM">Tightest turn, in metres.</param>
        /// <param name="Shapes">Shapes already measured.</param>
        /// <returns>The shape.</returns>
        private static SegmentShape ShapeOf
            (
            LifecyclePlanner.Segment Segment,
            Double RadiusM,
            Dictionary<LifecyclePlanner.Segment, SegmentShape> Shapes
            )
        {
            if (Shapes.TryGetValue(Segment, out SegmentShape Known))
            {
                return Known;
            }

            Boolean LongEnough = DrivabilityCheck.IsLongEnough(Segment.Points);
            SegmentShape Shape = new SegmentShape
            {
                LongEnough = LongEnough,
                Arrival = LongEnough ? DrivabilityCheck.ArrivalRadians(Segment.Points) : 0.0,
                Departure = LongEnough ? DrivabilityCheck.DepartureRadians(Segment.Points) : 0.0,
                Tight = IsConnector(Segment.Phase)
                    && DrivabilityCheck.CurvatureExceedsLimit(Segment.Points, RadiusM),
            };
            Shapes[Segment] = Shape;
            return Shape;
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
            HashSet<String> Failed,
            Dictionary<LifecyclePlanner.Segment, SegmentShape> Shapes
            )
        {
            List<Int32> Visible = new List<Int32>();
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                if (ShapeOf(Segments[Index], RadiusM, Shapes).LongEnough)
                {
                    Visible.Add(Index);
                }
            }

            for (Int32 Pair = 1; Pair < Visible.Count; Pair += 1)
            {
                Int32 Left = Visible[Pair - 1];
                Int32 Right = Visible[Pair];
                Boolean Jump = DrivabilityCheck.HeadingJumpExceedsAllowance(
                    Shapes[Segments[Left]].Departure,
                    Shapes[Segments[Right]].Arrival);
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

                        if (Shapes[Segments[Between]].Tight)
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
            Boolean AllowLeave = LeaveField.Allowed;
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
            // Measurement only. The centreline inserted above is unchanged.
            LeaveFieldMeasure.MarkJoinRepair(Rebuilt);
            Int32 Remove = Span.Right - Span.Left - 1;
            if (Remove > 0)
            {
                Segments.RemoveRange(Span.Left + 1, Remove);
            }

            Segments.Insert(Span.Left + 1, Rebuilt);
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

            if ((Best == null) && !LeaveFieldMeasure.RejectsOutsidePaths)
            {
                // A real exit already carries the heading, so Finish keeps the connector it had.
                // With no exit straight, the shortest in-field word can sample to a kink.
                if (SmallLoadRules.ExitStraightM < MIN_SHORT_EXIT_M)
                {
                    // Any other tangent word is a legal join.
                    List<DubinsConnector.Path> Words = DubinsConnector.AllWords(Start, End, RadiusM);
                    for (Int32 Index = 0; Index < Words.Count; Index += 1)
                    {
                        Consider(
                            SampleWord(Words[Index], Start, End, RadiusM),
                            Start,
                            End,
                            RadiusM,
                            Field,
                            true,
                            ref Best,
                            ref BestLength);
                    }
                }
                else if (Connected.Outside)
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

        /// <summary>
        /// Keeps a short exit where a missing exit straight would let a manual assist or a grade turn meet the work at an angle.
        /// The haul list is not touched. The drivability limits are not changed.
        /// A grade turn that would arrive off the lineup is rebuilt from the end of that exit.
        /// An exit the caller asked for, including one the field clipped to a stub, is left as it was drawn.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order. Updated in place.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <param name="Field">Field the short exit must stay inside.</param>
        private static void KeepShortExits
            (
            List<LifecyclePlanner.Segment> Segments,
            Double RadiusM,
            Grid Field
            )
        {
            // The requested exit is long enough to be its own segment. A clipped stub stays a stub.
            if (!(SmallLoadRules.ExitStraightM < MIN_SHORT_EXIT_M))
            {
                return;
            }

            Int32 Index = 0;
            while (Index < Segments.Count)
            {
                LifecyclePlanner.Segment Work = Segments[Index];
                if (!IsBladeDownWork(Work.Phase) || !DrivabilityCheck.IsLongEnough(Work.Points))
                {
                    Index += 1;
                    continue;
                }

                Int32 ExitIndex = -1;
                if ((Index + 1 < Segments.Count)
                    && (Segments[Index + 1].Phase == ExitPhaseFor(Work.Phase)))
                {
                    ExitIndex = Index + 1;
                }

                // A real exit already keeps the angle off the work.
                if ((ExitIndex >= 0)
                    && (PolylineLength(Segments[ExitIndex].Points) >= MIN_SHORT_EXIT_M))
                {
                    Index += 1;
                    continue;
                }

                Int32 After = (ExitIndex >= 0) ? ExitIndex + 1 : Index + 1;
                Int32 Next = FirstLongSegment(Segments, After);
                if ((Next < 0) || !IsAngledMeeting(Segments[Next].Phase))
                {
                    Index += 1;
                    continue;
                }

                Double WorkHeading = DrivabilityCheck.DepartureRadians(Work.Points);
                Boolean MeetsWork = DrivabilityCheck.HeadingJumpExceedsAllowance(
                    WorkHeading,
                    DrivabilityCheck.ArrivalRadians(Segments[Next].Points));
                Int32 Anchor = -1;
                Boolean MeetsGrade = false;
                if (Segments[Next].Phase == LifecyclePlanner.Phase.TurnToGrade)
                {
                    Anchor = FirstLongSegment(Segments, Next + 1);
                    if ((Anchor >= 0) && IsGradeAnchor(Segments[Anchor].Phase))
                    {
                        // The warning on Shop 2 is the turn arriving off the grade lineup, not off the fill.
                        MeetsGrade = DrivabilityCheck.HeadingJumpExceedsAllowance(
                            DrivabilityCheck.DepartureRadians(Segments[Next].Points),
                            DrivabilityCheck.ArrivalRadians(Segments[Anchor].Points));
                    }
                }

                if (!MeetsWork && !MeetsGrade)
                {
                    Index += 1;
                    continue;
                }

                List<(Double X, Double Y)> WorkPoints = Work.Points;
                (Double X, Double Y) WorkEnd = WorkPoints[WorkPoints.Count - 1];
                (Double X, Double Y) ExitEnd = ShortExitEnd(
                    WorkEnd,
                    WorkHeading,
                    Anchor,
                    Segments,
                    Field);
                if (Distance(WorkEnd, ExitEnd) < MIN_SHORT_EXIT_M)
                {
                    Index += 1;
                    continue;
                }

                // A grade reversal is committed only when the rebuilt turn arrives on the lineup.
                // Leaving the old turn in place keeps today's warning instead of inventing a new one.
                List<(Double X, Double Y)>? Rebuilt = null;
                if ((Segments[Next].Phase == LifecyclePlanner.Phase.TurnToGrade) && (Anchor >= 0))
                {
                    Double ExitHeading = Math.Atan2(ExitEnd.Y - WorkEnd.Y, ExitEnd.X - WorkEnd.X);
                    (Double X, Double Y) AnchorStart = Segments[Anchor].Points[0];
                    DubinsConnector.Pose StartPose = new DubinsConnector.Pose(ExitEnd.X, ExitEnd.Y, ExitHeading);
                    DubinsConnector.Pose EndPose = new DubinsConnector.Pose(
                        AnchorStart.X,
                        AnchorStart.Y,
                        DrivabilityCheck.ArrivalRadians(Segments[Anchor].Points));
                    Rebuilt = BuildTangentPath(
                        StartPose,
                        EndPose,
                        RadiusM,
                        Field,
                        LeaveField.Allowed);
                    if ((Rebuilt == null) || (Rebuilt.Count < 2))
                    {
                        Index += 1;
                        continue;
                    }
                }

                LifecyclePlanner.Phase Meeting = Segments[Next].Phase;
                PlaceShortExit(Segments, Index, ExitIndex, Work, WorkEnd, ExitEnd);
                // The exit is now long enough to be the next segment. The meeting is the assist or the grade turn.
                Int32 Connector = IndexOfPhase(Segments, Index + 1, Meeting);
                if (Connector < 0)
                {
                    Index += 1;
                    continue;
                }

                if (Rebuilt != null)
                {
                    Segments[Connector].Points.Clear();
                    Segments[Connector].Points.AddRange(Rebuilt);
                    LeaveFieldMeasure.MarkJoinRepair(Segments[Connector]);
                }
                else
                {
                    // The assist still runs to its old target. It now starts at the end of the short exit.
                    List<(Double X, Double Y)> ConnectorPoints = Segments[Connector].Points;
                    if ((ConnectorPoints.Count > 0) && (Distance(ConnectorPoints[0], WorkEnd) <= 0.05))
                    {
                        ConnectorPoints[0] = ExitEnd;
                        LeaveFieldMeasure.MarkJoinRepair(Segments[Connector]);
                    }
                }

                Index += 1;
            }
        }

        /// <summary>
        /// True for blade-down cut, fill, or grade.
        /// </summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>True when this is the work a short exit would leave.</returns>
        private static Boolean IsBladeDownWork
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return (Phase == LifecyclePlanner.Phase.Cut)
                || (Phase == LifecyclePlanner.Phase.Fill)
                || (Phase == LifecyclePlanner.Phase.Grade);
        }

        /// <summary>
        /// The exit phase that belongs after this work.
        /// </summary>
        /// <param name="Work">Cut, fill, or grade.</param>
        /// <returns>The matching exit phase.</returns>
        private static LifecyclePlanner.Phase ExitPhaseFor
            (
            LifecyclePlanner.Phase Work
            )
        {
            if (Work == LifecyclePlanner.Phase.Cut)
            {
                return LifecyclePlanner.Phase.ExitCut;
            }

            if (Work == LifecyclePlanner.Phase.Fill)
            {
                return LifecyclePlanner.Phase.ExitFill;
            }

            return LifecyclePlanner.Phase.ExitGrade;
        }

        /// <summary>
        /// True when this phase is a manual assist or the turn onto the grade.
        /// Those are the meetings a short exit is allowed to separate from the work.
        /// </summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>True for a manual assist or a grade turn.</returns>
        private static Boolean IsAngledMeeting
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return (Phase == LifecyclePlanner.Phase.ManualAssist)
                || (Phase == LifecyclePlanner.Phase.TurnToGrade);
        }

        /// <summary>
        /// True when the grade turn is supposed to arrive on this segment.
        /// </summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>True for the grade lineup or the grade work.</returns>
        private static Boolean IsGradeAnchor
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return (Phase == LifecyclePlanner.Phase.LineupGrade)
                || (Phase == LifecyclePlanner.Phase.Grade);
        }

        /// <summary>
        /// Index of the next segment with this phase.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First index to consider.</param>
        /// <param name="Phase">Phase to find.</param>
        /// <returns>The index, or -1 when none remains.</returns>
        private static Int32 IndexOfPhase
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            LifecyclePlanner.Phase Phase
            )
        {
            for (Int32 Index = Start; Index < Segments.Count; Index += 1)
            {
                if (Segments[Index].Phase == Phase)
                {
                    return Index;
                }
            }

            return -1;
        }

        /// <summary>
        /// Index of the next segment long enough to have a heading.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First index to consider.</param>
        /// <returns>The index, or -1 when none remains.</returns>
        private static Int32 FirstLongSegment
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start
            )
        {
            for (Int32 Index = Start; Index < Segments.Count; Index += 1)
            {
                if (DrivabilityCheck.IsLongEnough(Segments[Index].Points))
                {
                    return Index;
                }
            }

            return -1;
        }

        /// <summary>
        /// End of a short exit along the work heading, or on the grade lineup when that point is already there.
        /// The exit stays inside the field and is at most the entry straight.
        /// </summary>
        /// <param name="WorkEnd">Last point of the work.</param>
        /// <param name="WorkHeading">Departure heading, radians anticlockwise from east.</param>
        /// <param name="Anchor">Grade lineup index, or -1 when this is not a grade turn.</param>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Field">Field mask.</param>
        /// <returns>The exit end. Equal to <paramref name="WorkEnd"/> when no room exists.</returns>
        private static (Double X, Double Y) ShortExitEnd
            (
            (Double X, Double Y) WorkEnd,
            Double WorkHeading,
            Int32 Anchor,
            List<LifecyclePlanner.Segment> Segments,
            Grid Field
            )
        {
            if (Anchor >= 0)
            {
                (Double X, Double Y) AnchorStart = Segments[Anchor].Points[0];
                Double Dx = AnchorStart.X - WorkEnd.X;
                Double Dy = AnchorStart.Y - WorkEnd.Y;
                Double Dist = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                // The grade entry sits about one entry-length past the fill, facing back.
                // Ending the exit on that point makes the turn a reversal instead of a short straight.
                Double EntryM = SmallLoadRules.EntryLineupM;
                if ((Dist >= MIN_SHORT_EXIT_M)
                    && (Dist <= EntryM + 0.05)
                    && Field.ContainsWorldXy(AnchorStart.X, AnchorStart.Y)
                    && !DrivabilityCheck.HeadingJumpExceedsAllowance(WorkHeading, Math.Atan2(Dy, Dx)))
                {
                    return AnchorStart;
                }
            }

            Double Room = 0.0;
            Double Step = 0.25;
            Double CapM = SmallLoadRules.EntryLineupM;
            while ((Room + Step) <= CapM + 1e-6)
            {
                Double Next = Math.Min(CapM, Room + Step);
                Double X = WorkEnd.X + (Math.Cos(WorkHeading) * Next);
                Double Y = WorkEnd.Y + (Math.Sin(WorkHeading) * Next);
                if (!Field.ContainsWorldXy(X, Y))
                {
                    break;
                }

                Room = Next;
            }

            return (
                WorkEnd.X + (Math.Cos(WorkHeading) * Room),
                WorkEnd.Y + (Math.Sin(WorkHeading) * Room));
        }

        /// <summary>
        /// Writes the short exit onto the existing stub, or inserts one when the work has no exit segment.
        /// </summary>
        /// <param name="Segments">Lifecycle. Updated in place.</param>
        /// <param name="WorkIndex">Index of the blade-down work.</param>
        /// <param name="ExitIndex">Index of the exit stub, or -1 when there is none.</param>
        /// <param name="Work">The work segment.</param>
        /// <param name="WorkEnd">Last point of the work.</param>
        /// <param name="ExitEnd">End of the short exit.</param>
        private static void PlaceShortExit
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 WorkIndex,
            Int32 ExitIndex,
            LifecyclePlanner.Segment Work,
            (Double X, Double Y) WorkEnd,
            (Double X, Double Y) ExitEnd
            )
        {
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>
            {
                WorkEnd,
                ExitEnd,
            };
            if (ExitIndex >= 0)
            {
                LifecyclePlanner.Segment Exit = Segments[ExitIndex];
                Exit.Points.Clear();
                Exit.Points.AddRange(Points);
                LeaveFieldMeasure.MarkJoinRepair(Exit);
                return;
            }

            LifecyclePlanner.Segment Created = new LifecyclePlanner.Segment(
                ExitPhaseFor(Work.Phase),
                false,
                Points,
                Work.Loaded);
            Created.RouteNumber = Work.RouteNumber;
            LeaveFieldMeasure.MarkJoinRepair(Created);
            Segments.Insert(WorkIndex + 1, Created);
        }

        /// <summary>
        /// Tries the join repair's tangent connector with the mask as a hard wall.
        /// The published repair is not used and is not changed. A curve that leaves
        /// the mask is refused, including the fallback the published repair keeps.
        /// </summary>
        /// <param name="Start">Pose the previous anchor left on.</param>
        /// <param name="End">Pose the next anchor arrives on.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <param name="Field">Field mask.</param>
        /// <returns>An in-field centreline, or null when every tangent word leaves or kinks.</returns>
        internal static List<(Double X, Double Y)>? TryHardWall
            (
            DubinsConnector.Pose Start,
            DubinsConnector.Pose End,
            Double RadiusM,
            Grid Field
            )
        {
            // RejectsOutsidePaths skips the branch that keeps a leaving word.
            using (LeaveFieldMeasure.ForbidLeaving())
            {
                return BuildTangentPath(Start, End, RadiusM, Field, false);
            }
        }

        /// <summary>Straight distance between two points.</summary>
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
    }
}

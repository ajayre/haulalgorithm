using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Replaces published guidance that leaves the field when leaving is forbidden.
    /// The haul list is already fixed. A segment is replaced, never removed.
    /// A run that may leave the field is not touched.
    /// </summary>
    internal static class WallSafeGuidance
    {
        /// <summary>Consecutive segment ends must meet inside this distance.</summary>
        private const Double MEET_M = 0.05;

        /// <summary>
        /// Extra metres inside the half-width line while searching.
        /// The boundary measure samples at 0.1 m, and a point on a cell edge fails the mask test.
        /// </summary>
        private const Double FOOTPRINT_MARGIN_M = 0.05;

        /// <summary>Below this the lane runs along the wall. At or above it, the lane runs into the wall.</summary>
        private const Double APPROACH_DOT = 0.5;

        /// <summary>A lineup or exit this close to the lane heading is shifted with the lane.</summary>
        private const Double COLLINEAR_RAD = 20.0 * Math.PI / 180.0;

        /// <summary>Heading bins in the lattice. One step is a forward Dubins arc of this turn.</summary>
        private const Int32 HEADING_BINS = 16;

        /// <summary>Position bin of the closed set, in metres.</summary>
        private const Double BIN_M = 2.0;

        /// <summary>Expansions allowed in one lattice search.</summary>
        private const Int32 NODE_CAP = 1500;

        /// <summary>Final centreline samples, in metres. Matches the Dubins connector.</summary>
        private const Double PATH_SAMPLE_M = 0.5;

        /// <summary>
        /// Keeps every published segment inside the footprint when leaving is forbidden.
        /// Returns null when leaving is allowed, so a leave-on run is not rewritten.
        /// </summary>
        /// <param name="Segments">Published lifecycle in drive order. Updated in place.</param>
        /// <param name="RadiusM">Tractor turning radius in metres.</param>
        /// <param name="SampleSpacingM">Planner sample. The replacement uses a half-metre sample.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="EquipmentWidthFt">Full machine width in feet. Zero uses 14 ft.</param>
        /// <returns>The replacement report, or null when this stage does not run.</returns>
        internal static Report? Apply
            (
            List<LifecyclePlanner.Segment> Segments,
            Double RadiusM,
            Double SampleSpacingM,
            Grid Field,
            Double EquipmentWidthFt
            )
        {
            if (LeaveField.Allowed || (Segments == null) || (Field == null) || !(RadiusM > 0.0))
            {
                return null;
            }

            Double WidthFt = EquipmentWidthFt > 0.0 ? EquipmentWidthFt : 14.0;
            Double HalfM = WidthFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            Report Result = new Report();
            Result.HalfWidthM = HalfM;
            Stopwatch Clock = Stopwatch.StartNew();
            // Parallel lanes move first. The connector that follows is rebuilt from the new end.
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Segments[Index];
                if (!IsBladeDown(Segment) || FootprintOk(Segment.Points, Field, HalfM))
                {
                    continue;
                }

                if (TryOffset(Segments, Index, Field, HalfM, Result))
                {
                    Result.OffsetSegments += 1;
                }
            }

            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Segments[Index];
                if ((Segment == null) || (Segment.Phase == LifecyclePlanner.Phase.Start)
                    || (Segment.Phase == LifecyclePlanner.Phase.End))
                {
                    continue;
                }

                if (IsBladeDown(Segment))
                {
                    continue;
                }

                if (SegmentFits(Segments, Index, Field, HalfM))
                {
                    continue;
                }

                TryReplaceConnector(Segments, Index, Field, HalfM, RadiusM, Result);
            }

            // A replacement that opened a gap is put back. The old path stays, and it is counted.
            RestoreBrokenJoints(Segments, Result);
            Result.RecomputeCells(Field, HalfM);
            DropCellsStillCovered(Segments, Field, HalfM, Result);
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Segments[Index];
                if ((Segment == null) || (Segment.Phase == LifecyclePlanner.Phase.Start)
                    || (Segment.Phase == LifecyclePlanner.Phase.End))
                {
                    continue;
                }

                // Decision 5. The existing path is still published. It is named and counted.
                Boolean Outside = !FootprintOk(Segment.Points, Field, HalfM);
                Boolean OpenJoint = !IsBladeDown(Segment) && !SegmentFits(Segments, Index, Field, HalfM);
                if (Outside || OpenJoint)
                {
                    (Double X, Double Y) At = Segment.Points.Count > 0 ? Segment.Points[0] : (0.0, 0.0);
                    Warn(Result, Segment, At);
                }
            }
            Result.RebuildWithheld();
            Clock.Stop();
            Result.SearchSeconds = Clock.Elapsed.TotalSeconds;
            return Result;
        }

        /// <summary>
        /// Shifts a blade-down lane inward until its footprint is inside the mask.
        /// A lane that is driving into the wall is left for the early turn.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Blade-down segment.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="Result">Receives the cells the shift uncovers.</param>
        /// <returns>True when the lane moved.</returns>
        private static Boolean TryOffset
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            Grid Field,
            Double HalfM,
            Report Result
            )
        {
            LifecyclePlanner.Segment Segment = Segments[Index];
            if (!InwardDirection(Segment.Points, Field, HalfM, out Double Nx, out Double Ny))
            {
                return false;
            }

            List<(Double X, Double Y)> Original = Copy(Segment.Points);
            Double Low = 0.0;
            // The centreline may sit more than a metre outside. The cap has to cover that plus the half width.
            Double Furthest = 0.0;
            foreach ((Double X, Double Y) Point in Original)
            {
                Furthest = Math.Max(Furthest, Field.MetresOutside(Point.X, Point.Y, out _));
            }

            Double High = HalfM + Furthest + 1.0;
            List<(Double X, Double Y)> Best = Original;
            // The smallest shift that clears the footprint. A larger shift uncovers more ground.
            for (Int32 Step = 0; Step < 12; Step += 1)
            {
                Double Mid = (Low + High) * 0.5;
                List<(Double X, Double Y)> Shifted = Shift(Original, Nx * Mid, Ny * Mid);
                if (FootprintOk(Shifted, Field, HalfM))
                {
                    Best = Shifted;
                    High = Mid;
                }
                else
                {
                    Low = Mid;
                }
            }

            if (ReferenceEquals(Best, Original) || !FootprintOk(Best, Field, HalfM))
            {
                return false;
            }

            Double Moved = Math.Sqrt(Math.Pow(Best[0].X - Original[0].X, 2.0) + Math.Pow(Best[0].Y - Original[0].Y, 2.0));
            if (Moved < 0.02)
            {
                return false;
            }

            ReplacePoints(Segment, Best);
            Result.Note(Segment, ChangeClass.Offset, Original, Best);

            // The shared end of a colinear lineup or exit moves with the lane so the joint stays shut.
            ShiftColinearNeighbor(Segments, Index - 1, Segment, Nx, Ny, Moved, Result);
            ShiftColinearNeighbor(Segments, Index + 1, Segment, Nx, Ny, Moved, Result);
            return true;
        }

        /// <summary>
        /// Moves a lineup or exit that points the same way as the lane, by the same inset.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Neighbor index. Ignored when it is off the ends.</param>
        /// <param name="Lane">Lane that was inset.</param>
        /// <param name="Nx">Inward east component.</param>
        /// <param name="Ny">Inward north component.</param>
        /// <param name="DistanceM">Inset distance in metres.</param>
        /// <param name="Result">Receives the change.</param>
        private static void ShiftColinearNeighbor
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            LifecyclePlanner.Segment Lane,
            Double Nx,
            Double Ny,
            Double DistanceM,
            Report Result
            )
        {
            if ((Index < 0) || (Index >= Segments.Count))
            {
                return;
            }

            LifecyclePlanner.Segment Neighbor = Segments[Index];
            if ((Neighbor == null) || IsBladeDown(Neighbor) || !DrivabilityCheck.IsLongEnough(Neighbor.Points)
                || !DrivabilityCheck.IsLongEnough(Lane.Points))
            {
                return;
            }

            Double LaneHeading = DrivabilityCheck.DepartureRadians(Lane.Points);
            Double NeighborHeading = DrivabilityCheck.DepartureRadians(Neighbor.Points);
            if (Math.Abs(DubinsConnector.WrapPi(LaneHeading - NeighborHeading)) > COLLINEAR_RAD)
            {
                return;
            }

            List<(Double X, Double Y)> Original = Copy(Neighbor.Points);
            ReplacePoints(Neighbor, Shift(Original, Nx * DistanceM, Ny * DistanceM));
            Result.Note(Neighbor, ChangeClass.Offset, Original, Neighbor.Points);
        }

        /// <summary>
        /// Replaces one blade-up segment with a forward path that stays inside the footprint.
        /// When an end has no room because the lane runs into the wall, that lane is curved first.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Blade-up segment to replace.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Result">Receives the search and any early turn.</param>
        /// <returns>True when the segment was replaced.</returns>
        private static Boolean TryReplaceConnector
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            Grid Field,
            Double HalfM,
            Double RadiusM,
            Report Result
            )
        {
            if (!TryPoseBefore(Segments, Index, out DubinsConnector.Pose Start)
                || !TryPoseAfter(Segments, Index, out DubinsConnector.Pose Goal))
            {
                return false;
            }

            // Prefer the real ends. A lane is curved only when no forward path can leave them.
            List<(Double X, Double Y)>? Path = Search(Start, Goal, Field, HalfM, RadiusM, Result);
            if ((Path != null) && Accept(Path, Start, Goal, Field, HalfM, RadiusM))
            {
                LifecyclePlanner.Segment Ready = Segments[Index];
                List<(Double X, Double Y)> ReadyOriginal = Copy(Ready.Points);
                ReplacePoints(Ready, Path);
                Result.Note(Ready, ChangeClass.Connector, ReadyOriginal, Path);
                Result.ConnectorSegments += 1;
                return true;
            }

            LifecyclePlanner.Segment? PreviousLane = (Index > 0) && IsBladeDown(Segments[Index - 1])
                ? Segments[Index - 1]
                : null;
            LifecyclePlanner.Segment? NextLane = ((Index + 1) < Segments.Count) && IsBladeDown(Segments[Index + 1])
                ? Segments[Index + 1]
                : null;
            if (TryEarlyTurn(PreviousLane, AtEnd: true, ref Start, Goal, PoseIsStart: true, Field, HalfM, RadiusM, Result, out Path)
                || TryEarlyTurn(NextLane, AtEnd: false, ref Goal, Start, PoseIsStart: false, Field, HalfM, RadiusM, Result, out Path))
            {
                // The curved lane is already published. The connector uses the path that fit.
            }
            else if (TryEarlyTurnBoth(PreviousLane, NextLane, ref Start, ref Goal, Field, HalfM, RadiusM, Result, out Path))
            {
            }
            else
            {
                return false;
            }

            if ((Path == null) || !Accept(Path, Start, Goal, Field, HalfM, RadiusM))
            {
                return false;
            }

            LifecyclePlanner.Segment Segment = Segments[Index];
            List<(Double X, Double Y)> Original = Copy(Segment.Points);
            ReplacePoints(Segment, Path);
            Result.Note(Segment, ChangeClass.Connector, Original, Path);
            Result.ConnectorSegments += 1;
            return true;
        }

        /// <summary>
        /// Curves one blade-down end, smallest pull first, until a forward path reaches the other pose.
        /// Dubins is tried for each curve. One lattice search is used from the most inset curve that stays inside.
        /// </summary>
        /// <param name="Lane">Blade-down lane. Null does nothing.</param>
        /// <param name="AtEnd">True to curve the last part. False curves the first part.</param>
        /// <param name="Pose">End pose. Updated when a curve is kept.</param>
        /// <param name="Other">The pose that is not being curved.</param>
        /// <param name="PoseIsStart">True when <paramref name="Pose"/> is the connector start.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Result">Receives the early-turn change and the search count.</param>
        /// <param name="Path">The connector centreline when one fits.</param>
        /// <returns>True when the curved lane and a path are both published.</returns>
        private static Boolean TryEarlyTurn
            (
            LifecyclePlanner.Segment? Lane,
            Boolean AtEnd,
            ref DubinsConnector.Pose Pose,
            DubinsConnector.Pose Other,
            Boolean PoseIsStart,
            Grid Field,
            Double HalfM,
            Double RadiusM,
            Report Result,
            out List<(Double X, Double Y)>? Path
            )
        {
            Path = null;
            if ((Lane == null) || (Lane.Points.Count < 2))
            {
                return false;
            }

            List<(Double X, Double Y)> Original = Copy(Lane.Points);
            List<(Double X, Double Y)>? Inset = null;
            DubinsConnector.Pose InsetPose = Pose;
            Double[] Pulls = new Double[] { 2.0, 4.0, 8.0, 12.0, 18.0, 26.0 };
            Double[] Angles = new Double[] { 40.0, 70.0, 110.0, 150.0 };
            foreach (Double Pull in Pulls)
            {
                foreach (Double AngleDeg in Angles)
                {
                    foreach (Boolean TurnLeft in new Boolean[] { WallIsOnTheRight(Pose, Field, HalfM), !WallIsOnTheRight(Pose, Field, HalfM) })
                    {
                        Boolean AppliedCurve = TryApplyCurve(Original, AtEnd, Pull, AngleDeg * Math.PI / 180.0, TurnLeft, RadiusM, Field, HalfM, out List<(Double X, Double Y)> Curved, out DubinsConnector.Pose Turned);
                        Boolean Inside = AppliedCurve && FootprintOk(Curved, Field, HalfM);
                        if (!Inside)
                        {
                            continue;
                        }

                        // The pose heading has to be the heading the join check will read off the lane.
                        // The arc tangent and that chord can differ by more than the 8 degree allowance.
                        Turned = MatchJoinHeading(Curved, AtEnd, Turned);
                        // The lattice starts only when this end has room at that heading.
                        // A curve whose blade still hangs out is not inset far enough.
                        if (!Room(Turned, Field, HalfM))
                        {
                            continue;
                        }

                        DubinsConnector.Pose Start = PoseIsStart ? Turned : Other;
                        DubinsConnector.Pose Goal = PoseIsStart ? Other : Turned;
                        List<(Double X, Double Y)>? Direct = TryDubins(Start, Goal, Field, HalfM, RadiusM);
                        if ((Direct != null) && Accept(Direct, Start, Goal, Field, HalfM, RadiusM))
                        {
                            ReplacePoints(Lane, Curved);
                            Pose = Turned;
                            Result.Note(Lane, ChangeClass.EarlyTurn, Original, Curved);
                            Result.EarlyTurnSegments += 1;
                            Path = Direct;
                            return true;
                        }

                        // Keep the furthest pull that stayed inside, for the one lattice attempt.
                        Inset = Curved;
                        InsetPose = Turned;
                    }
                }
            }

            if (Inset == null)
            {
                ReplacePoints(Lane, Original);
                return false;
            }

            DubinsConnector.Pose LatticeStart = PoseIsStart ? InsetPose : Other;
            DubinsConnector.Pose LatticeGoal = PoseIsStart ? Other : InsetPose;
            if (!Room(LatticeStart, Field, HalfM) || !Room(LatticeGoal, Field, HalfM))
            {
                // The end we did not curve still hangs off the mask. A search cannot start there.
                ReplacePoints(Lane, Original);
                return false;
            }

            List<(Double X, Double Y)>? Searched = Search(LatticeStart, LatticeGoal, Field, HalfM, RadiusM, Result);
            if ((Searched != null) && Accept(Searched, LatticeStart, LatticeGoal, Field, HalfM, RadiusM))
            {
                ReplacePoints(Lane, Inset);
                Pose = InsetPose;
                Result.Note(Lane, ChangeClass.EarlyTurn, Original, Inset);
                Result.EarlyTurnSegments += 1;
                Path = Searched;
                return true;
            }

            ReplacePoints(Lane, Original);
            return false;
        }

        /// <summary>
        /// Curves both ends when curving one of them still leaves no in-field path.
        /// One lattice search is run from the most inset pair that stays inside.
        /// </summary>
        /// <param name="Previous">Lane whose end is curved. Null skips.</param>
        /// <param name="Next">Lane whose start is curved. Null skips.</param>
        /// <param name="Start">Connector start. Updated when the pair is kept.</param>
        /// <param name="Goal">Connector goal. Updated when the pair is kept.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Result">Receives the early-turn changes.</param>
        /// <param name="Path">The connector centreline when one fits.</param>
        /// <returns>True when both curves and a path are published.</returns>
        private static Boolean TryEarlyTurnBoth
            (
            LifecyclePlanner.Segment? Previous,
            LifecyclePlanner.Segment? Next,
            ref DubinsConnector.Pose Start,
            ref DubinsConnector.Pose Goal,
            Grid Field,
            Double HalfM,
            Double RadiusM,
            Report Result,
            out List<(Double X, Double Y)>? Path
            )
        {
            Path = null;
            if ((Previous == null) || (Next == null))
            {
                return false;
            }

            List<(Double X, Double Y)> PreviousOriginal = Copy(Previous.Points);
            List<(Double X, Double Y)> NextOriginal = Copy(Next.Points);
            Double[] Pulls = new Double[] { 2.0, 4.0, 8.0, 12.0, 18.0, 26.0 };
            Double[] Angles = new Double[] { 40.0, 70.0, 110.0, 150.0 };
            List<(Double X, Double Y)>? BestPrevious = null;
            List<(Double X, Double Y)>? BestNext = null;
            DubinsConnector.Pose BestStart = Start;
            DubinsConnector.Pose BestGoal = Goal;
            Boolean PreviousLeft = WallIsOnTheRight(Start, Field, HalfM);
            Boolean NextLeft = WallIsOnTheRight(Goal, Field, HalfM);
            foreach (Double Pull in Pulls)
            {
                foreach (Double AngleDeg in Angles)
                {
                    Double AngleRad = AngleDeg * Math.PI / 180.0;
                    foreach (Boolean TurnPreviousLeft in new Boolean[] { PreviousLeft, !PreviousLeft })
                    {
                        foreach (Boolean TurnNextLeft in new Boolean[] { NextLeft, !NextLeft })
                        {
                            if (!CurveEnd(PreviousOriginal, true, Pull, AngleRad, TurnPreviousLeft, RadiusM, Field, HalfM, out List<(Double X, Double Y)> CurvedEnd, out DubinsConnector.Pose TurnedStart))
                            {
                                continue;
                            }

                            if (!CurveEnd(NextOriginal, false, Pull, AngleRad, TurnNextLeft, RadiusM, Field, HalfM, out List<(Double X, Double Y)> CurvedStart, out DubinsConnector.Pose TurnedGoal))
                            {
                                continue;
                            }

                            List<(Double X, Double Y)>? Direct = TryDubins(TurnedStart, TurnedGoal, Field, HalfM, RadiusM);
                            if ((Direct != null) && Accept(Direct, TurnedStart, TurnedGoal, Field, HalfM, RadiusM))
                            {
                                ReplacePoints(Previous, CurvedEnd);
                                ReplacePoints(Next, CurvedStart);
                                Start = TurnedStart;
                                Goal = TurnedGoal;
                                Result.Note(Previous, ChangeClass.EarlyTurn, PreviousOriginal, CurvedEnd);
                                Result.Note(Next, ChangeClass.EarlyTurn, NextOriginal, CurvedStart);
                                Result.EarlyTurnSegments += 2;
                                Path = Direct;
                                return true;
                            }

                            BestPrevious = CurvedEnd;
                            BestNext = CurvedStart;
                            BestStart = TurnedStart;
                            BestGoal = TurnedGoal;
                        }
                    }
                }
            }

            if ((BestPrevious == null) || (BestNext == null))
            {
                return false;
            }

            List<(Double X, Double Y)>? Searched = Search(BestStart, BestGoal, Field, HalfM, RadiusM, Result);
            if ((Searched == null) || !Accept(Searched, BestStart, BestGoal, Field, HalfM, RadiusM))
            {
                return false;
            }

            ReplacePoints(Previous, BestPrevious);
            ReplacePoints(Next, BestNext);
            Start = BestStart;
            Goal = BestGoal;
            Result.Note(Previous, ChangeClass.EarlyTurn, PreviousOriginal, BestPrevious);
            Result.Note(Next, ChangeClass.EarlyTurn, NextOriginal, BestNext);
            Result.EarlyTurnSegments += 2;
            Path = Searched;
            return true;
        }

        /// <summary>
        /// Curves one lane end and keeps it only when the new pose has room at the join heading.
        /// </summary>
        /// <param name="Original">Lane before this attempt.</param>
        /// <param name="AtEnd">True when the turn is at the end of the lane.</param>
        /// <param name="PullM">How far back along the lane the turn starts, in metres.</param>
        /// <param name="AngleRad">Turn angle in radians.</param>
        /// <param name="TurnLeft">True to arc left.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="Curved">The lane with the turn spliced on.</param>
        /// <param name="Turned">Pose at the new end, with the join heading.</param>
        /// <returns>False when the arc leaves or the new end still has no room.</returns>
        private static Boolean CurveEnd
            (
            List<(Double X, Double Y)> Original,
            Boolean AtEnd,
            Double PullM,
            Double AngleRad,
            Boolean TurnLeft,
            Double RadiusM,
            Grid Field,
            Double HalfM,
            out List<(Double X, Double Y)> Curved,
            out DubinsConnector.Pose Turned
            )
        {
            if (!TryApplyCurve(Original, AtEnd, PullM, AngleRad, TurnLeft, RadiusM, Field, HalfM, out Curved, out Turned)
                || !FootprintOk(Curved, Field, HalfM))
            {
                return false;
            }

            Turned = MatchJoinHeading(Curved, AtEnd, Turned);
            return Room(Turned, Field, HalfM);
        }

        /// <summary>
        /// Builds one early turn. The arc turns away from the side of the lane that is outside the mask.
        /// </summary>
        /// <param name="Original">Lane before this attempt.</param>
        /// <param name="AtEnd">True when the turn is at the end of the lane.</param>
        /// <param name="PullM">How far back along the lane the turn starts, in metres.</param>
        /// <param name="AngleRad">Turn angle in radians.</param>
        /// <param name="TurnLeft">True to arc left. False arcs right.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="Curved">The lane with the turn spliced on. Empty when the turn does not fit.</param>
        /// <param name="Turned">Pose at the new end.</param>
        /// <returns>True when the arc itself stays inside the footprint.</returns>
        private static Boolean TryApplyCurve
            (
            List<(Double X, Double Y)> Original,
            Boolean AtEnd,
            Double PullM,
            Double AngleRad,
            Boolean TurnLeft,
            Double RadiusM,
            Grid Field,
            Double HalfM,
            out List<(Double X, Double Y)> Curved,
            out DubinsConnector.Pose Turned
            )
        {
            Curved = new List<(Double X, Double Y)>();
            Turned = default;
            List<(Double X, Double Y)> Source = AtEnd ? Original : Reversed(Original);
            if (!PointAtDistance(Source, PolylineLength(Source) - PullM, out DubinsConnector.Pose At, out List<(Double X, Double Y)> Prefix))
            {
                return false;
            }

            DubinsConnector.PieceKind Kind = TurnLeft ? DubinsConnector.PieceKind.Left : DubinsConnector.PieceKind.Right;
            Double ArcLength = RadiusM * AngleRad;
            List<(Double X, Double Y)> Arc = new List<(Double X, Double Y)>();
            DubinsConnector.Pose Cursor = At;
            Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(ArcLength / PATH_SAMPLE_M));
            for (Int32 Step = 1; Step <= Steps; Step += 1)
            {
                Cursor = DubinsConnector.Advance(At, Kind, ArcLength * Step / Steps, RadiusM);
                if (!Room(Cursor, Field, HalfM))
                {
                    return false;
                }

                Arc.Add((Cursor.X, Cursor.Y));
            }

            Curved.AddRange(Prefix);
            Curved.AddRange(Arc);
            if (!AtEnd)
            {
                Curved.Reverse();
                // The stored heading is the travel direction. Reversing the point list flips it.
                Turned = new DubinsConnector.Pose(Cursor.X, Cursor.Y, DubinsConnector.WrapPi(Cursor.HeadingRad + Math.PI));
            }
            else
            {
                Turned = Cursor;
            }

            return Curved.Count >= 2;
        }

        /// <summary>
        /// Replaces the arc tangent with the heading the drivability join will measure on the curved lane.
        /// </summary>
        /// <param name="Curved">Lane with the turn spliced on.</param>
        /// <param name="AtEnd">True when the turn is at the end of the lane.</param>
        /// <param name="Turned">Pose at the new end.</param>
        /// <returns>The same position with the join heading.</returns>
        private static DubinsConnector.Pose MatchJoinHeading
            (
            List<(Double X, Double Y)> Curved,
            Boolean AtEnd,
            DubinsConnector.Pose Turned
            )
        {
            if (!DrivabilityCheck.IsLongEnough(Curved))
            {
                return Turned;
            }

            Double Heading = AtEnd
                ? DrivabilityCheck.DepartureRadians(Curved)
                : DrivabilityCheck.ArrivalRadians(Curved);
            return new DubinsConnector.Pose(Turned.X, Turned.Y, Heading);
        }

        /// <summary>
        /// Forward lattice of straight and minimum-radius arcs on the mask shrunk by half the machine width.
        /// A Dubins word is used when one already stays inside, and again to finish from a lattice pose.
        /// </summary>
        /// <param name="Start">Pose the path must leave.</param>
        /// <param name="Goal">Pose the path must reach.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Result">Counts the search.</param>
        /// <returns>The centreline, or null when no forward path stays inside.</returns>
        private static List<(Double X, Double Y)>? Search
            (
            DubinsConnector.Pose Start,
            DubinsConnector.Pose Goal,
            Grid Field,
            Double HalfM,
            Double RadiusM,
            Report Result
            )
        {
            Result.Searches += 1;
            List<(Double X, Double Y)>? Direct = TryDubins(Start, Goal, Field, HalfM, RadiusM);
            if (Direct != null)
            {
                return Direct;
            }

            if (!Room(Start, Field, HalfM) || !Room(Goal, Field, HalfM))
            {
                // The endpoint itself hangs off the mask. The lattice has no legal start.
                return null;
            }

            List<SearchNode> Nodes = new List<SearchNode>();
            PriorityQueue<Int32, Double> Open = new PriorityQueue<Int32, Double>();
            HashSet<(Int32 X, Int32 Y, Int32 H)> Popped = new HashSet<(Int32 X, Int32 Y, Int32 H)>();
            Nodes.Add(new SearchNode(Start, 0.0, -1, DubinsConnector.PieceKind.Straight, 0.0));
            Open.Enqueue(0, DubinsConnector.ShortestLengthM(Start, Goal, RadiusM));
            Double Arc = RadiusM * (2.0 * Math.PI / HEADING_BINS);
            (DubinsConnector.PieceKind Kind, Double LengthM)[] Steps = new (DubinsConnector.PieceKind, Double)[]
            {
                (DubinsConnector.PieceKind.Straight, 2.0),
                (DubinsConnector.PieceKind.Straight, Math.Max(4.0, RadiusM * 0.75)),
                (DubinsConnector.PieceKind.Left, Arc),
                (DubinsConnector.PieceKind.Right, Arc),
            };
            Int32 Expanded = 0;
            Double Limit = DubinsConnector.ShortestLengthM(Start, Goal, RadiusM) * 6.0 + 150.0;
            while ((Open.Count > 0) && (Expanded < NODE_CAP))
            {
                Int32 Index = Open.Dequeue();
                SearchNode Node = Nodes[Index];
                (Int32 X, Int32 Y, Int32 H) Key = BinOf(Node.Pose);
                if (!Popped.Add(Key))
                {
                    continue;
                }

                Expanded += 1;
                Result.Expansions += 1;
                Double Remaining = DubinsConnector.ShortestLengthM(Node.Pose, Goal, RadiusM);
                if (Remaining < (RadiusM * 8.0))
                {
                    List<(Double X, Double Y)>? Shot = TryDubins(Node.Pose, Goal, Field, HalfM, RadiusM);
                    if (Shot != null)
                    {
                        return Join(Nodes, Index, Shot);
                    }
                }

                for (Int32 Step = 0; Step < Steps.Length; Step += 1)
                {
                    if (!PrimitiveFits(Node.Pose, Steps[Step].Kind, Steps[Step].LengthM, RadiusM, Field, HalfM, out DubinsConnector.Pose Next))
                    {
                        continue;
                    }

                    Double G = Node.G + Steps[Step].LengthM;
                    if (G > Limit)
                    {
                        continue;
                    }

                    Int32 Child = Nodes.Count;
                    Nodes.Add(new SearchNode(Next, G, Index, Steps[Step].Kind, Steps[Step].LengthM));
                    Open.Enqueue(Child, G + DubinsConnector.ShortestLengthM(Next, Goal, RadiusM));
                }
            }

            return null;
        }

        /// <summary>
        /// Shortest Dubins word whose footprint stays inside the mask.
        /// </summary>
        /// <param name="Start">Start pose.</param>
        /// <param name="Goal">Goal pose.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <returns>The centreline, or null when every word leaves.</returns>
        private static List<(Double X, Double Y)>? TryDubins
            (
            DubinsConnector.Pose Start,
            DubinsConnector.Pose Goal,
            Grid Field,
            Double HalfM,
            Double RadiusM
            )
        {
            List<DubinsConnector.Path> Words = DubinsConnector.AllWords(Start, Goal, RadiusM);
            DubinsConnector.Path? Best = null;
            foreach (DubinsConnector.Path Word in Words)
            {
                if ((Best != null) && (Word.LengthM >= Best.LengthM))
                {
                    continue;
                }

                List<DubinsConnector.Pose> Samples = DubinsConnector.Sample(Start, Word.Pieces, PATH_SAMPLE_M, RadiusM, Goal);
                if (SamplesStayInside(Samples, Field, HalfM))
                {
                    Best = Word;
                }
            }

            if (Best == null)
            {
                return null;
            }

            List<DubinsConnector.Pose> Chosen = DubinsConnector.Sample(Start, Best.Pieces, PATH_SAMPLE_M, RadiusM, Goal);
            return PosesToPoints(Chosen, Start, Goal);
        }

        /// <summary>
        /// True when a forward step stays inside the footprint, including the stricter search margin.
        /// </summary>
        /// <param name="Start">Pose at the start of the step.</param>
        /// <param name="Kind">Straight, left, or right.</param>
        /// <param name="LengthM">Step length in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="End">Pose at the end of the step.</param>
        /// <returns>False when any sample leaves.</returns>
        private static Boolean PrimitiveFits
            (
            DubinsConnector.Pose Start,
            DubinsConnector.PieceKind Kind,
            Double LengthM,
            Double RadiusM,
            Grid Field,
            Double HalfM,
            out DubinsConnector.Pose End
            )
        {
            End = Start;
            Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(LengthM / PATH_SAMPLE_M));
            for (Int32 Step = 1; Step <= Steps; Step += 1)
            {
                End = DubinsConnector.Advance(Start, Kind, LengthM * Step / Steps, RadiusM);
                if (!Room(End, Field, HalfM + FOOTPRINT_MARGIN_M))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// True when the centreline and both side offsets lie in the mask.
        /// The search passes a slightly larger half-width so a later 0.1 m sample stays off the cell edge.
        /// </summary>
        /// <param name="Pose">Pose to test.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Offset of each side, in metres.</param>
        /// <returns>False when any of the three points is outside.</returns>
        private static Boolean Room
            (
            DubinsConnector.Pose Pose,
            Grid Field,
            Double HalfM
            )
        {
            if (!Field.ContainsWorldXy(Pose.X, Pose.Y))
            {
                return false;
            }

            Double Nx = -Math.Sin(Pose.HeadingRad);
            Double Ny = Math.Cos(Pose.HeadingRad);
            return Field.ContainsWorldXy(Pose.X + (Nx * HalfM), Pose.Y + (Ny * HalfM))
                && Field.ContainsWorldXy(Pose.X - (Nx * HalfM), Pose.Y - (Ny * HalfM));
        }

        /// <summary>
        /// True when a centreline, sampled like the boundary measure, keeps the footprint inside.
        /// </summary>
        /// <param name="Points">Centreline.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <returns>False when any 0.1 m sample leaves.</returns>
        private static Boolean FootprintOk
            (
            List<(Double X, Double Y)>? Points,
            Grid Field,
            Double HalfM
            )
        {
            if ((Points == null) || (Points.Count == 0))
            {
                return false;
            }

            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                (Double X, Double Y) A = Points[Index];
                (Double X, Double Y) B = Points[Math.Min(Index + 1, Points.Count - 1)];
                if (Index == (Points.Count - 1))
                {
                    B = Points[Math.Max(0, Index - 1)];
                }

                Double Dx = B.X - A.X;
                Double Dy = B.Y - A.Y;
                if ((Index < (Points.Count - 1)) && (Math.Sqrt((Dx * Dx) + (Dy * Dy)) > 0.1))
                {
                    Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Math.Sqrt((Dx * Dx) + (Dy * Dy)) / 0.1));
                    for (Int32 Step = 0; Step <= Steps; Step += 1)
                    {
                        Double T = (Double)Step / Steps;
                        if (!PointOk(Field, A.X + (Dx * T), A.Y + (Dy * T), Dx, Dy, HalfM))
                        {
                            return false;
                        }
                    }
                }
                else if (!PointOk(Field, A.X, A.Y, Dx, Dy, HalfM))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>True when one sample and its two side offsets are inside the mask.</summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <param name="Dx">Piece east component. Zero has no side offset.</param>
        /// <param name="Dy">Piece north component.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <returns>False when the centre or either side is outside.</returns>
        private static Boolean PointOk
            (
            Grid Field,
            Double X,
            Double Y,
            Double Dx,
            Double Dy,
            Double HalfM
            )
        {
            if (!Field.ContainsWorldXy(X, Y))
            {
                return false;
            }

            Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
            if (!(Length > 1e-9) || !(HalfM > 0.0))
            {
                return true;
            }

            Double Nx = -Dy / Length;
            Double Ny = Dx / Length;
            return Field.ContainsWorldXy(X + (Nx * HalfM), Y + (Ny * HalfM))
                && Field.ContainsWorldXy(X - (Nx * HalfM), Y - (Ny * HalfM));
        }

        /// <summary>
        /// True when this segment already stays inside and meets both neighbors.
        /// Those segments are not rebuilt.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Segment under test.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <returns>False when the footprint leaves or a joint is open.</returns>
        private static Boolean SegmentFits
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            Grid Field,
            Double HalfM
            )
        {
            LifecyclePlanner.Segment Segment = Segments[Index];
            if (!FootprintOk(Segment.Points, Field, HalfM))
            {
                return false;
            }

            if ((Index > 0) && !JointOk(Segments[Index - 1], Segment))
            {
                return false;
            }

            if ((Index + 1 < Segments.Count) && !JointOk(Segment, Segments[Index + 1]))
            {
                return false;
            }

            return true;
        }

        /// <summary>True when two segments meet and their headings are inside the drivability join.</summary>
        /// <param name="Left">Earlier segment.</param>
        /// <param name="Right">Later segment.</param>
        /// <returns>False when the gap or the heading change is too large.</returns>
        private static Boolean JointOk
            (
            LifecyclePlanner.Segment Left,
            LifecyclePlanner.Segment Right
            )
        {
            if ((Left.Points.Count == 0) || (Right.Points.Count == 0))
            {
                return false;
            }

            (Double X, Double Y) End = Left.Points[Left.Points.Count - 1];
            (Double X, Double Y) Start = Right.Points[0];
            Double Gap = Math.Sqrt(Math.Pow(End.X - Start.X, 2.0) + Math.Pow(End.Y - Start.Y, 2.0));
            if (Gap > MEET_M)
            {
                return false;
            }

            if (!DrivabilityCheck.IsLongEnough(Left.Points) || !DrivabilityCheck.IsLongEnough(Right.Points))
            {
                return true;
            }

            return !DrivabilityCheck.HeadingJumpExceedsAllowance(
                DrivabilityCheck.DepartureRadians(Left.Points),
                DrivabilityCheck.ArrivalRadians(Right.Points));
        }

        /// <summary>
        /// True when a candidate may be published.
        /// It has to meet both poses, stay inside, and pass the existing curvature and join checks.
        /// </summary>
        /// <param name="Points">Candidate centreline.</param>
        /// <param name="Start">Pose it must leave.</param>
        /// <param name="Goal">Pose it must reach.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="RadiusM">Turning radius in metres.</param>
        /// <returns>False when the candidate would itself be illegal.</returns>
        private static Boolean Accept
            (
            List<(Double X, Double Y)> Points,
            DubinsConnector.Pose Start,
            DubinsConnector.Pose Goal,
            Grid Field,
            Double HalfM,
            Double RadiusM
            )
        {
            if (Points.Count < 2)
            {
                return false;
            }

            if (!FootprintOk(Points, Field, HalfM))
            {
                return false;
            }

            if (!IsForward(Points))
            {
                return false;
            }

            Points[0] = (Start.X, Start.Y);
            Points[Points.Count - 1] = (Goal.X, Goal.Y);
            if (DrivabilityCheck.CurvatureExceedsLimit(Points, RadiusM))
            {
                return false;
            }

            if (!DrivabilityCheck.IsLongEnough(Points))
            {
                return true;
            }

            Double Arrival = DrivabilityCheck.ArrivalRadians(Points);
            Double Departure = DrivabilityCheck.DepartureRadians(Points);
            if (DrivabilityCheck.HeadingJumpExceedsAllowance(Start.HeadingRad, Arrival)
                || DrivabilityCheck.HeadingJumpExceedsAllowance(Departure, Goal.HeadingRad))
            {
                return false;
            }

            return true;
        }

        /// <summary>True when every chord continues forward. A cusp or a reversal is rejected.</summary>
        /// <param name="Points">Centreline.</param>
        /// <returns>False when a corner turns back on itself.</returns>
        private static Boolean IsForward
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double PreviousX = 0.0;
            Double PreviousY = 0.0;
            Boolean Have = false;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length < 1e-6)
                {
                    continue;
                }

                if (Have && (((PreviousX * Dx) + (PreviousY * Dy)) < 0.0))
                {
                    return false;
                }

                PreviousX = Dx / Length;
                PreviousY = Dy / Length;
                Have = true;
            }

            return true;
        }

        /// <summary>Pose a connector must leave: the previous segment's end, or this segment's start.</summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Connector index.</param>
        /// <param name="Pose">The pose.</param>
        /// <returns>False when there is no point to leave from.</returns>
        private static Boolean TryPoseBefore
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            out DubinsConnector.Pose Pose
            )
        {
            Pose = default;
            LifecyclePlanner.Segment Current = Segments[Index];
            if ((Index > 0) && (Segments[Index - 1].Points.Count > 0))
            {
                LifecyclePlanner.Segment Previous = Segments[Index - 1];
                (Double X, Double Y) Point = Previous.Points[Previous.Points.Count - 1];
                if (!TryHeading(Segments, Index - 1, AtEnd: true, out Double Heading))
                {
                    return false;
                }

                Pose = new DubinsConnector.Pose(Point.X, Point.Y, Heading);
                return true;
            }

            if (Current.Points.Count == 0)
            {
                return false;
            }

            if (!TryHeading(Segments, Index, AtEnd: false, out Double Own))
            {
                return false;
            }

            Pose = new DubinsConnector.Pose(Current.Points[0].X, Current.Points[0].Y, Own);
            return true;
        }

        /// <summary>Pose a connector must reach: the next segment's start, or this segment's end.</summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Connector index.</param>
        /// <param name="Pose">The pose.</param>
        /// <returns>False when there is no point to reach.</returns>
        private static Boolean TryPoseAfter
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            out DubinsConnector.Pose Pose
            )
        {
            Pose = default;
            LifecyclePlanner.Segment Current = Segments[Index];
            if ((Index + 1 < Segments.Count) && (Segments[Index + 1].Points.Count > 0))
            {
                LifecyclePlanner.Segment Next = Segments[Index + 1];
                if (!TryHeading(Segments, Index + 1, AtEnd: false, out Double Heading))
                {
                    return false;
                }

                Pose = new DubinsConnector.Pose(Next.Points[0].X, Next.Points[0].Y, Heading);
                return true;
            }

            if (Current.Points.Count == 0)
            {
                return false;
            }

            if (!TryHeading(Segments, Index, AtEnd: true, out Double Own))
            {
                return false;
            }

            (Double X, Double Y) End = Current.Points[Current.Points.Count - 1];
            Pose = new DubinsConnector.Pose(End.X, End.Y, Own);
            return true;
        }

        /// <summary>
        /// Heading the drivability check will use at one end of a segment.
        /// A stub has no heading of its own, so the nearest long segment is used.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Index">Segment the joint sits on.</param>
        /// <param name="AtEnd">True for the departure. False for the arrival.</param>
        /// <param name="Heading">Heading in radians anticlockwise from east.</param>
        /// <returns>False when no segment in that direction is long enough.</returns>
        private static Boolean TryHeading
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            Boolean AtEnd,
            out Double Heading
            )
        {
            Heading = 0.0;
            Int32 Step = AtEnd ? -1 : 1;
            for (Int32 Cursor = Index; (Cursor >= 0) && (Cursor < Segments.Count); Cursor += Step)
            {
                if (!DrivabilityCheck.IsLongEnough(Segments[Cursor].Points))
                {
                    continue;
                }

                Heading = AtEnd
                    ? DrivabilityCheck.DepartureRadians(Segments[Cursor].Points)
                    : DrivabilityCheck.ArrivalRadians(Segments[Cursor].Points);
                return true;
            }

            return false;
        }

        /// <summary>
        /// Puts back any replacement that left two segments more than 0.05 m apart
        /// or opened a heading jump the original join did not have.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Result">Loses the reverted change and gains a warning when the kept path leaves.</param>
        private static void RestoreBrokenJoints
            (
            List<LifecyclePlanner.Segment> Segments,
            Report Result
            )
        {
            Boolean Moved = true;
            while (Moved)
            {
                Moved = false;
                for (Int32 Index = 0; Index < (Segments.Count - 1); Index += 1)
                {
                    if (JointOk(Segments[Index], Segments[Index + 1]))
                    {
                        continue;
                    }

                    // Only a joint this stage opened is put back. A jump that was already there stays.
                    Boolean Restored = Result.Restore(Segments[Index]) | Result.Restore(Segments[Index + 1]);
                    if (Restored)
                    {
                        Moved = true;
                    }
                }
            }
        }

        /// <summary>
        /// Drops a reported cell that some final blade-down lane still covers.
        /// The soil is still cut. It is not residue.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="Result">Cell sets to trim.</param>
        private static void DropCellsStillCovered
            (
            List<LifecyclePlanner.Segment> Segments,
            Grid Field,
            Double HalfM,
            Report Result
            )
        {
            if ((Result.OffsetCells.Count == 0) && (Result.CurvedCells.Count == 0))
            {
                return;
            }

            HashSet<(Int32 Bx, Int32 By)> Still = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (!IsBladeDown(Segment))
                {
                    continue;
                }

                foreach ((Int32 Bx, Int32 By) Cell in Cover(Field, Segment.Points, HalfM))
                {
                    Still.Add(Cell);
                }
            }

            Result.OffsetCells.RemoveWhere(Cell => Still.Contains(Cell));
            Result.CurvedCells.RemoveWhere(Cell => Still.Contains(Cell));
        }

        /// <summary>Warns that this segment was kept because no forward in-field path exists.</summary>
        /// <param name="Result">Report that counts the warning.</param>
        /// <param name="Segment">Segment that was kept.</param>
        /// <param name="At">Location named in the warning.</param>
        private static void Warn
            (
            Report Result,
            LifecyclePlanner.Segment Segment,
            (Double X, Double Y) At
            )
        {
            Result.Warnings += 1;
            Result.Kept.Add(Segment);
            Result.Issues.Add(new DrivabilityIssue(
                Segment.RouteNumber,
                String.Format(
                    CultureInfo.InvariantCulture,
                    "Route {0} is not drivable: no forward in-field path at {1:F1}, {2:F1}.",
                    Segment.RouteNumber,
                    At.X,
                    At.Y)));
        }

        /// <summary>True when the right-hand side of the pose is the side that leaves the mask.</summary>
        /// <param name="Pose">Pose at the turn.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <returns>True when the wall is on the right and the turn should be to the left.</returns>
        private static Boolean WallIsOnTheRight
            (
            DubinsConnector.Pose Pose,
            Grid Field,
            Double HalfM
            )
        {
            Double Nx = -Math.Sin(Pose.HeadingRad);
            Double Ny = Math.Cos(Pose.HeadingRad);
            Boolean LeftOut = !Field.ContainsWorldXy(Pose.X + (Nx * HalfM), Pose.Y + (Ny * HalfM));
            Boolean RightOut = !Field.ContainsWorldXy(Pose.X - (Nx * HalfM), Pose.Y - (Ny * HalfM));
            if (RightOut && !LeftOut)
            {
                return true;
            }

            if (LeftOut && !RightOut)
            {
                return false;
            }

            // Neither side is out at this pose. Look one width further and turn away from that side.
            Boolean FarRight = !Field.ContainsWorldXy(Pose.X - (Nx * HalfM * 2.0), Pose.Y - (Ny * HalfM * 2.0));
            return FarRight;
        }

        /// <summary>
        /// Mean inward direction for a lane whose footprint leaves broadside.
        /// A lane aimed at the wall returns false so the early turn can take it.
        /// </summary>
        /// <param name="Points">Lane centreline.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <param name="Nx">Unit inward east component.</param>
        /// <param name="Ny">Unit inward north component.</param>
        /// <returns>False when the lane is not running along the wall.</returns>
        private static Boolean InwardDirection
            (
            List<(Double X, Double Y)> Points,
            Grid Field,
            Double HalfM,
            out Double Nx,
            out Double Ny
            )
        {
            Nx = 0.0;
            Ny = 0.0;
            Double SumX = 0.0;
            Double SumY = 0.0;
            Int32 Parallel = 0;
            Int32 Into = 0;
            for (Int32 Index = 0; Index < (Points.Count - 1); Index += 1)
            {
                Double Dx = Points[Index + 1].X - Points[Index].X;
                Double Dy = Points[Index + 1].Y - Points[Index].Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length < 1e-6)
                {
                    continue;
                }

                Double Fx = Dx / Length;
                Double Fy = Dy / Length;
                Double Sx = -Fy;
                Double Sy = Fx;
                Boolean LeftOut = !Field.ContainsWorldXy(Points[Index].X + (Sx * HalfM), Points[Index].Y + (Sy * HalfM));
                Boolean RightOut = !Field.ContainsWorldXy(Points[Index].X - (Sx * HalfM), Points[Index].Y - (Sy * HalfM));
                if (!LeftOut && !RightOut)
                {
                    continue;
                }

                Double InX = LeftOut ? -Sx : Sx;
                Double InY = LeftOut ? -Sy : Sy;
                if (LeftOut && RightOut)
                {
                    // The centreline itself is outside, so neither side sample can see the field.
                    // The inward direction is toward the nearest valid cell. A centre that is
                    // inside with both sides out does not fit a single shift.
                    Double Outside = Field.MetresOutside(Points[Index].X, Points[Index].Y, out String Side);
                    if (!(Outside > 0.0))
                    {
                        Into += 1;
                        continue;
                    }

                    Double TowardX = 0.0;
                    Double TowardY = 0.0;
                    if (Side == "east")
                    {
                        TowardX = -1.0;
                    }
                    else if (Side == "west")
                    {
                        TowardX = 1.0;
                    }
                    else if (Side == "north")
                    {
                        TowardY = -1.0;
                    }
                    else if (Side == "south")
                    {
                        TowardY = 1.0;
                    }

                    Double Whole = Math.Abs((Fx * -TowardX) + (Fy * -TowardY));
                    if (Whole >= APPROACH_DOT)
                    {
                        Into += 1;
                    }
                    else
                    {
                        Parallel += 1;
                        SumX += TowardX;
                        SumY += TowardY;
                    }

                    continue;
                }

                Double Approach = Math.Abs((Fx * -InX) + (Fy * -InY));
                if (Approach >= APPROACH_DOT)
                {
                    Into += 1;
                }
                else
                {
                    Parallel += 1;
                    SumX += InX;
                    SumY += InY;
                }
            }

            if ((Parallel == 0) || (Parallel < Into))
            {
                return false;
            }

            Double Scale = Math.Sqrt((SumX * SumX) + (SumY * SumY));
            if (Scale < 1e-6)
            {
                return false;
            }

            Nx = SumX / Scale;
            Ny = SumY / Scale;
            return true;
        }

        /// <summary>Cell centres within half the blade of a centreline.</summary>
        /// <param name="Field">Grid that owns the cells.</param>
        /// <param name="Points">Centreline.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <returns>The covered valid cells.</returns>
        private static HashSet<(Int32 Bx, Int32 By)> Cover
            (
            Grid Field,
            List<(Double X, Double Y)> Points,
            Double HalfM
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Hit = new HashSet<(Int32 Bx, Int32 By)>();
            if ((Points.Count == 0) || !(Field.GridSizeM > 0.0))
            {
                return Hit;
            }

            Double MinX = Points[0].X;
            Double MaxX = Points[0].X;
            Double MinY = Points[0].Y;
            Double MaxY = Points[0].Y;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                MinX = Math.Min(MinX, Points[Index].X);
                MaxX = Math.Max(MaxX, Points[Index].X);
                MinY = Math.Min(MinY, Points[Index].Y);
                MaxY = Math.Max(MaxY, Points[Index].Y);
            }

            Int32 X0 = Math.Max(0, (Int32)Math.Floor((MinX - HalfM - Field.MinX) / Field.GridSizeM));
            Int32 X1 = Math.Min(Field.Width - 1, (Int32)Math.Floor((MaxX + HalfM - Field.MinX) / Field.GridSizeM));
            Int32 Y0 = Math.Max(0, (Int32)Math.Floor((MinY - HalfM - Field.MinY) / Field.GridSizeM));
            Int32 Y1 = Math.Min(Field.Height - 1, (Int32)Math.Floor((MaxY + HalfM - Field.MinY) / Field.GridSizeM));
            for (Int32 By = Y0; By <= Y1; By += 1)
            {
                for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                {
                    if (!Field.Valid[By, Bx])
                    {
                        continue;
                    }

                    (Double X, Double Y) Center = Field.CellCenterXy(Bx, By);
                    if (DistanceToPolyline(Center, Points) <= HalfM)
                    {
                        Hit.Add((Bx, By));
                    }
                }
            }

            return Hit;
        }

        /// <summary>Distance from a point to a polyline, in metres.</summary>
        /// <param name="Point">The point.</param>
        /// <param name="Points">Polyline.</param>
        /// <returns>The distance. Zero when the point list is empty is avoided by the caller.</returns>
        private static Double DistanceToPolyline
            (
            (Double X, Double Y) Point,
            List<(Double X, Double Y)> Points
            )
        {
            Double Best = Double.PositiveInfinity;
            if (Points.Count == 1)
            {
                return Math.Sqrt(Math.Pow(Point.X - Points[0].X, 2.0) + Math.Pow(Point.Y - Points[0].Y, 2.0));
            }

            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Best = Math.Min(Best, DistanceToSegment(Point, Points[Index - 1], Points[Index]));
            }

            return Best;
        }

        /// <summary>Distance from a point to a finite segment.</summary>
        /// <param name="Point">The point.</param>
        /// <param name="A">Segment start.</param>
        /// <param name="B">Segment end.</param>
        /// <returns>The distance in metres.</returns>
        private static Double DistanceToSegment
            (
            (Double X, Double Y) Point,
            (Double X, Double Y) A,
            (Double X, Double Y) B
            )
        {
            Double Dx = B.X - A.X;
            Double Dy = B.Y - A.Y;
            Double Length2 = (Dx * Dx) + (Dy * Dy);
            Double T = Length2 < 1e-12 ? 0.0 : (((Point.X - A.X) * Dx) + ((Point.Y - A.Y) * Dy)) / Length2;
            T = Math.Max(0.0, Math.Min(1.0, T));
            Double X = A.X + (Dx * T);
            Double Y = A.Y + (Dy * T);
            return Math.Sqrt(Math.Pow(Point.X - X, 2.0) + Math.Pow(Point.Y - Y, 2.0));
        }

        /// <summary>True when the segment is cut, fill, or grade.</summary>
        /// <param name="Segment">Segment, or null.</param>
        /// <returns>False for a blade-up segment.</returns>
        private static Boolean IsBladeDown
            (
            LifecyclePlanner.Segment? Segment
            )
        {
            if (Segment == null)
            {
                return false;
            }

            return (Segment.Phase == LifecyclePlanner.Phase.Cut)
                || (Segment.Phase == LifecyclePlanner.Phase.Fill)
                || (Segment.Phase == LifecyclePlanner.Phase.Grade);
        }

        /// <summary>Copies a centreline so a later edit can be undone.</summary>
        /// <param name="Points">Source points.</param>
        /// <returns>A new list.</returns>
        private static List<(Double X, Double Y)> Copy
            (
            List<(Double X, Double Y)> Points
            )
        {
            return new List<(Double X, Double Y)>(Points);
        }

        /// <summary>Replaces a segment's points without replacing the segment.</summary>
        /// <param name="Segment">Segment that keeps its phase and route.</param>
        /// <param name="Points">New centreline.</param>
        private static void ReplacePoints
            (
            LifecyclePlanner.Segment Segment,
            List<(Double X, Double Y)> Points
            )
        {
            Segment.Points.Clear();
            Segment.Points.AddRange(Points);
        }

        /// <summary>Translates a centreline.</summary>
        /// <param name="Points">Source.</param>
        /// <param name="Dx">East shift in metres.</param>
        /// <param name="Dy">North shift in metres.</param>
        /// <returns>The shifted copy.</returns>
        private static List<(Double X, Double Y)> Shift
            (
            List<(Double X, Double Y)> Points,
            Double Dx,
            Double Dy
            )
        {
            List<(Double X, Double Y)> Moved = new List<(Double X, Double Y)>(Points.Count);
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                Moved.Add((Points[Index].X + Dx, Points[Index].Y + Dy));
            }

            return Moved;
        }

        /// <summary>Length of a polyline in metres.</summary>
        /// <param name="Points">Polyline.</param>
        /// <returns>The length.</returns>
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
        /// Point and heading a given distance along a polyline, plus the prefix up to that point.
        /// </summary>
        /// <param name="Points">Polyline in drive order.</param>
        /// <param name="DistanceM">Distance from the start, in metres.</param>
        /// <param name="At">Pose at that station.</param>
        /// <param name="Prefix">Points from the start through that station.</param>
        /// <returns>False when the distance is past the end.</returns>
        private static Boolean PointAtDistance
            (
            List<(Double X, Double Y)> Points,
            Double DistanceM,
            out DubinsConnector.Pose At,
            out List<(Double X, Double Y)> Prefix
            )
        {
            At = default;
            Prefix = new List<(Double X, Double Y)>();
            if (Points.Count == 0)
            {
                return false;
            }

            Prefix.Add(Points[0]);
            Double Walked = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if ((Walked + Length) >= DistanceM)
                {
                    Double T = Length < 1e-9 ? 0.0 : (DistanceM - Walked) / Length;
                    Double X = Points[Index - 1].X + (Dx * T);
                    Double Y = Points[Index - 1].Y + (Dy * T);
                    Prefix.Add((X, Y));
                    At = new DubinsConnector.Pose(X, Y, Math.Atan2(Dy, Dx));
                    return true;
                }

                Walked += Length;
                Prefix.Add(Points[Index]);
            }

            return false;
        }

        /// <summary>Reverses a centreline. The caller flips the heading.</summary>
        /// <param name="Points">Source.</param>
        /// <returns>A reversed copy.</returns>
        private static List<(Double X, Double Y)> Reversed
            (
            List<(Double X, Double Y)> Points
            )
        {
            List<(Double X, Double Y)> Copy = new List<(Double X, Double Y)>(Points);
            Copy.Reverse();
            return Copy;
        }

        /// <summary>True when every sampled pose keeps the search footprint inside.</summary>
        /// <param name="Samples">Dubins samples.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the equipment width, in metres.</param>
        /// <returns>False when one sample leaves.</returns>
        private static Boolean SamplesStayInside
            (
            List<DubinsConnector.Pose> Samples,
            Grid Field,
            Double HalfM
            )
        {
            for (Int32 Index = 0; Index < Samples.Count; Index += 1)
            {
                if (!Room(Samples[Index], Field, HalfM + FOOTPRINT_MARGIN_M))
                {
                    return false;
                }
            }

            return Samples.Count >= 2;
        }

        /// <summary>Converts poses to a centreline that starts and ends on the two poses.</summary>
        /// <param name="Samples">Poses in drive order.</param>
        /// <param name="Start">Required start.</param>
        /// <param name="Goal">Required end.</param>
        /// <returns>The centreline.</returns>
        private static List<(Double X, Double Y)> PosesToPoints
            (
            List<DubinsConnector.Pose> Samples,
            DubinsConnector.Pose Start,
            DubinsConnector.Pose Goal
            )
        {
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>(Samples.Count);
            foreach (DubinsConnector.Pose Sample in Samples)
            {
                Points.Add((Sample.X, Sample.Y));
            }

            if (Points.Count == 0)
            {
                Points.Add((Start.X, Start.Y));
            }

            Points[0] = (Start.X, Start.Y);
            Points[Points.Count - 1] = (Goal.X, Goal.Y);
            if (Points.Count == 1)
            {
                Points.Add((Goal.X, Goal.Y));
            }

            return Points;
        }

        /// <summary>Stitches the lattice centreline up to a node onto the finishing Dubins word.</summary>
        /// <param name="Nodes">Search nodes.</param>
        /// <param name="Index">Node the word starts from.</param>
        /// <param name="Shot">Dubins centreline, including its start.</param>
        /// <returns>The full centreline.</returns>
        private static List<(Double X, Double Y)> Join
            (
            List<SearchNode> Nodes,
            Int32 Index,
            List<(Double X, Double Y)> Shot
            )
        {
            return RebuildChain(Nodes, Index, Shot);
        }

        /// <summary>
        /// Walks the parent links and samples each stored step with the turning radius implied by an arc,
        /// then appends the finishing word.
        /// </summary>
        /// <param name="Nodes">Search nodes.</param>
        /// <param name="Index">Node the word starts from.</param>
        /// <param name="Shot">Finishing centreline.</param>
        /// <returns>The full centreline.</returns>
        private static List<(Double X, Double Y)> RebuildChain
            (
            List<SearchNode> Nodes,
            Int32 Index,
            List<(Double X, Double Y)> Shot
            )
        {
            List<Int32> Order = new List<Int32>();
            Int32 Cursor = Index;
            while (Cursor >= 0)
            {
                Order.Add(Cursor);
                Cursor = Nodes[Cursor].Parent;
            }

            Order.Reverse();
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>
            {
                (Nodes[Order[0]].Pose.X, Nodes[Order[0]].Pose.Y),
            };
            for (Int32 Step = 1; Step < Order.Count; Step += 1)
            {
                SearchNode Node = Nodes[Order[Step]];
                SearchNode Parent = Nodes[Node.Parent];
                // An arc's radius is length/angle. A straight uses the length as the advance distance.
                Double RadiusM = Node.Kind == DubinsConnector.PieceKind.Straight
                    ? 1.0
                    : Node.LengthM / (2.0 * Math.PI / HEADING_BINS);
                Int32 Samples = Math.Max(1, (Int32)Math.Ceiling(Node.LengthM / PATH_SAMPLE_M));
                for (Int32 Sample = 1; Sample <= Samples; Sample += 1)
                {
                    DubinsConnector.Pose At = DubinsConnector.Advance(Parent.Pose, Node.Kind, Node.LengthM * Sample / Samples, RadiusM);
                    Points.Add((At.X, At.Y));
                }
            }

            for (Int32 Sample = 1; Sample < Shot.Count; Sample += 1)
            {
                Points.Add(Shot[Sample]);
            }

            return Points;
        }

        /// <summary>
        /// Closed-set bin of a pose. Position and heading are separate so a large easting
        /// cannot collide with a northing.
        /// </summary>
        /// <param name="Pose">Pose to bin.</param>
        /// <returns>The bin.</returns>
        private static (Int32 X, Int32 Y, Int32 H) BinOf
            (
            DubinsConnector.Pose Pose
            )
        {
            Int32 Ix = (Int32)Math.Floor(Pose.X / BIN_M);
            Int32 Iy = (Int32)Math.Floor(Pose.Y / BIN_M);
            Double Turns = DubinsConnector.WrapPi(Pose.HeadingRad) / (2.0 * Math.PI);
            if (Turns < 0.0)
            {
                Turns += 1.0;
            }

            Int32 Ih = (Int32)Math.Round(Turns * HEADING_BINS) % HEADING_BINS;
            if (Ih < 0)
            {
                Ih += HEADING_BINS;
            }

            return (Ix, Iy, Ih);
        }

        /// <summary>One lattice node. Parent -1 is the start.</summary>
        private readonly struct SearchNode
        {
            /// <summary>Initializes one node.</summary>
            /// <param name="Pose">Continuous pose.</param>
            /// <param name="G">Path length from the start, in metres.</param>
            /// <param name="Parent">Index of the previous node, or -1.</param>
            /// <param name="Kind">Step that reached this node.</param>
            /// <param name="LengthM">Length of that step, in metres.</param>
            public SearchNode
                (
                DubinsConnector.Pose Pose,
                Double G,
                Int32 Parent,
                DubinsConnector.PieceKind Kind,
                Double LengthM
                )
            {
                this.Pose = Pose;
                this.G = G;
                this.Parent = Parent;
                this.Kind = Kind;
                this.LengthM = LengthM;
            }

            /// <summary>Gets the pose.</summary>
            public DubinsConnector.Pose Pose { get; }

            /// <summary>Gets the path length from the start, in metres.</summary>
            public Double G { get; }

            /// <summary>Gets the previous node index, or -1 at the start.</summary>
            public Int32 Parent { get; }

            /// <summary>Gets the step kind.</summary>
            public DubinsConnector.PieceKind Kind { get; }

            /// <summary>Gets the step length in metres.</summary>
            public Double LengthM { get; }
        }

        /// <summary>Which replacement produced the published geometry.</summary>
        internal enum ChangeClass
        {
            /// <summary>A blade-up connector was replaced.</summary>
            Connector,

            /// <summary>A blade-down end was curved so a connector could start.</summary>
            EarlyTurn,

            /// <summary>A lane parallel to the wall was shifted inward.</summary>
            Offset,
        }

        /// <summary>
        /// What the forward replacement changed, and the hours of each class once timing has run.
        /// </summary>
        internal sealed class Report
        {
            /// <summary>Initializes an empty report.</summary>
            public Report()
            {
                OffsetCells = new HashSet<(Int32 Bx, Int32 By)>();
                CurvedCells = new HashSet<(Int32 Bx, Int32 By)>();
                WithheldCells = new HashSet<(Int32 Bx, Int32 By)>();
                Issues = new List<DrivabilityIssue>();
                Kept = new HashSet<LifecyclePlanner.Segment>();
                Changes = new List<Change>();
            }

            /// <summary>Gets the half width used for the footprint, in metres.</summary>
            internal Double HalfWidthM { get; set; }

            /// <summary>Gets cells an inward shift no longer covers.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> OffsetCells { get; }

            /// <summary>Gets cells a curved lane end no longer covers.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> CurvedCells { get; }

            /// <summary>Gets the cells withheld from the end surface. The haul still owns them.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> WithheldCells { get; }

            /// <summary>Gets decision-5 warnings. The existing path was kept.</summary>
            internal List<DrivabilityIssue> Issues { get; }

            /// <summary>Gets segments whose existing path was kept.</summary>
            internal HashSet<LifecyclePlanner.Segment> Kept { get; }

            /// <summary>Gets how many connectors were replaced.</summary>
            internal Int32 ConnectorSegments { get; set; }

            /// <summary>Gets how many lane ends were curved.</summary>
            internal Int32 EarlyTurnSegments { get; set; }

            /// <summary>Gets how many lanes were offset.</summary>
            internal Int32 OffsetSegments { get; set; }

            /// <summary>Gets how many decision-5 warnings were recorded.</summary>
            internal Int32 Warnings { get; set; }

            /// <summary>Gets how many connector searches ran.</summary>
            internal Int32 Searches { get; set; }

            /// <summary>Gets how many lattice nodes were expanded.</summary>
            internal Int32 Expansions { get; set; }

            /// <summary>Gets how long the replacement took, in seconds.</summary>
            internal Double SearchSeconds { get; set; }

            /// <summary>Gets the deterministic hours added by replaced connectors. Negative when they got shorter.</summary>
            internal Double ConnectorDetHours { get; private set; }

            /// <summary>Gets the deterministic hours added by early turns.</summary>
            internal Double EarlyDetHours { get; private set; }

            /// <summary>Gets the deterministic hours added by offsets.</summary>
            internal Double OffsetDetHours { get; private set; }

            /// <summary>Gets the scheduled hours added by replaced connectors.</summary>
            internal Double ConnectorSchedHours { get; private set; }

            /// <summary>Gets the scheduled hours added by early turns.</summary>
            internal Double EarlySchedHours { get; private set; }

            /// <summary>Gets the scheduled hours added by offsets.</summary>
            internal Double OffsetSchedHours { get; private set; }

            /// <summary>Gets the deterministic hours of the path before this stage.</summary>
            internal Double BaselineDetHours { get; private set; }

            /// <summary>Gets the deterministic hours of the published path.</summary>
            internal Double PublishedDetHours { get; private set; }

            /// <summary>Gets planned offset cells that carry haul depth.</summary>
            internal Int32 OffsetPlannedCells { get; private set; }

            /// <summary>Gets how many of those sit on the mask edge.</summary>
            internal Int32 OffsetEdgeCells { get; private set; }

            /// <summary>Gets the planned volume of the offset cells, in BCY.</summary>
            internal Double OffsetBcy { get; private set; }

            /// <summary>Gets planned curved-end cells that carry haul depth.</summary>
            internal Int32 CurvedPlannedCells { get; private set; }

            /// <summary>Gets the planned volume of the curved-end cells, in BCY.</summary>
            internal Double CurvedBcy { get; private set; }

            /// <summary>Gets the replacements, including the geometry they replaced.</summary>
            private List<Change> Changes { get; }

            /// <summary>Records a replacement. The first original points of a segment are kept.</summary>
            /// <param name="Segment">Segment that changed.</param>
            /// <param name="Class">Which decision changed it.</param>
            /// <param name="Original">Points before any change from this stage.</param>
            /// <param name="Current">Points now.</param>
            internal void Note
                (
                LifecyclePlanner.Segment Segment,
                ChangeClass Class,
                List<(Double X, Double Y)> Original,
                List<(Double X, Double Y)> Current
                )
            {
                Change? Existing = Find(Segment);
                if (Existing == null)
                {
                    Changes.Add(new Change(Segment, Class, Copy(Original), Copy(Current)));
                    return;
                }

                Existing.Class = Class;
                Existing.Current = Copy(Current);
            }

            /// <summary>Drops a change and leaves the segment's points to the caller.</summary>
            /// <param name="Segment">Segment to forget.</param>
            internal void Forget
                (
                LifecyclePlanner.Segment Segment
                )
            {
                Change? Existing = Find(Segment);
                if (Existing != null)
                {
                    Changes.Remove(Existing);
                }
            }

            /// <summary>True when this stage still has a change for the segment.</summary>
            /// <param name="Segment">Segment.</param>
            /// <returns>False when it was restored or never changed.</returns>
            internal Boolean Owns
                (
                LifecyclePlanner.Segment Segment
                )
            {
                return Find(Segment) != null;
            }

            /// <summary>
            /// Puts the original points back and drops the change.
            /// </summary>
            /// <param name="Segment">Segment to restore.</param>
            /// <returns>True when a change was removed.</returns>
            internal Boolean Restore
                (
                LifecyclePlanner.Segment Segment
                )
            {
                Change? Existing = Find(Segment);
                if (Existing == null)
                {
                    return false;
                }

                ReplacePoints(Segment, Existing.Original);
                Changes.Remove(Existing);
                if (Existing.Class == ChangeClass.Connector)
                {
                    ConnectorSegments = Math.Max(0, ConnectorSegments - 1);
                }
                else if (Existing.Class == ChangeClass.EarlyTurn)
                {
                    EarlyTurnSegments = Math.Max(0, EarlyTurnSegments - 1);
                }
                else
                {
                    OffsetSegments = Math.Max(0, OffsetSegments - 1);
                }

                return true;
            }

            /// <summary>
            /// Folds another report into this one.
            /// The earlier original points win when both reports changed the same segment.
            /// </summary>
            /// <param name="Other">Report to absorb. Null is ignored.</param>
            internal void Absorb
                (
                Report? Other
                )
            {
                if (Other == null)
                {
                    return;
                }

                foreach ((Int32 Bx, Int32 By) Cell in Other.OffsetCells)
                {
                    OffsetCells.Add(Cell);
                }

                foreach ((Int32 Bx, Int32 By) Cell in Other.CurvedCells)
                {
                    CurvedCells.Add(Cell);
                }

                foreach (LifecyclePlanner.Segment Segment in Other.Kept)
                {
                    Kept.Add(Segment);
                }

                Issues.AddRange(Other.Issues);
                Warnings += Other.Warnings;
                Searches += Other.Searches;
                Expansions += Other.Expansions;
                SearchSeconds += Other.SearchSeconds;
                foreach (Change Change in Other.Changes)
                {
                    Change? Existing = Find(Change.Segment);
                    if (Existing == null)
                    {
                        Changes.Add(Change);
                        Count(Change.Class, 1);
                    }
                    else
                    {
                        Existing.Class = Change.Class;
                        Existing.Current = Change.Current;
                    }
                }

                if (HalfWidthM <= 0.0)
                {
                    HalfWidthM = Other.HalfWidthM;
                }
            }

            /// <summary>
            /// Times the published path and the path with each class put back.
            /// The difference is the hours of that class. A negative value is a shorter path.
            /// </summary>
            /// <param name="Lifecycle">Published lifecycle. Its points are restored before this returns.</param>
            /// <param name="Options">The same speeds the published timing uses.</param>
            internal void AttributeHours
                (
                LifecyclePlanner.Result Lifecycle,
                GuidanceTiming.Options Options
                )
            {
                if ((Lifecycle == null) || (Options == null) || (Changes.Count == 0))
                {
                    return;
                }

                GuidanceTiming.Result Published = GuidanceTiming.Estimate(Lifecycle, Options);
                PublishedDetHours = (Published.MotionSeconds + Published.EventSeconds) / Constants.SECONDS_PER_HOUR;
                Double PublishedSched = Published.TotalSeconds / Constants.SECONDS_PER_HOUR;
                BaselineDetHours = HoursOf(Lifecycle, Options, Changes, out Double BaselineSched);
                ConnectorDetHours = PublishedDetHours - HoursOf(Lifecycle, Options, OfClass(ChangeClass.Connector), out Double ConnectorSched);
                EarlyDetHours = PublishedDetHours - HoursOf(Lifecycle, Options, OfClass(ChangeClass.EarlyTurn), out Double EarlySched);
                OffsetDetHours = PublishedDetHours - HoursOf(Lifecycle, Options, OfClass(ChangeClass.Offset), out Double OffsetSched);
                ConnectorSchedHours = PublishedSched - ConnectorSched;
                EarlySchedHours = PublishedSched - EarlySched;
                OffsetSchedHours = PublishedSched - OffsetSched;
                // BaselineSched is the fully restored clock. It is kept so a fall can be compared.
                BaselineSchedHours = BaselineSched;
            }

            /// <summary>Gets the scheduled hours of the path before this stage.</summary>
            internal Double BaselineSchedHours { get; private set; }

            /// <summary>
            /// Fills the planned cell counts and BCY from the haul cells.
            /// A cell that is not on a pass adds nothing.
            /// </summary>
            /// <param name="Passes">Published hauls.</param>
            /// <param name="Grid">Grid that owns the cell area.</param>
            internal void SumPlannedVolumes
                (
                IReadOnlyList<Pass>? Passes,
                Grid Grid
                )
            {
                Dictionary<(Int32 Bx, Int32 By), Double> Depth = new Dictionary<(Int32 Bx, Int32 By), Double>();
                if (Passes != null)
                {
                    for (Int32 Index = 0; Index < Passes.Count; Index += 1)
                    {
                        Pass? Trip = Passes[Index];
                        if (Trip == null)
                        {
                            continue;
                        }

                        AddDepth(Depth, Trip.CutCells);
                        AddDepth(Depth, Trip.FillCells);
                    }
                }

                Double Area = (Grid != null) ? Grid.AreaM2 : 0.0;
                OffsetPlannedCells = 0;
                OffsetEdgeCells = 0;
                OffsetBcy = 0.0;
                CurvedPlannedCells = 0;
                CurvedBcy = 0.0;
                foreach ((Int32 Bx, Int32 By) Cell in OffsetCells)
                {
                    if (!Depth.TryGetValue(Cell, out Double Metres) || !(Metres > 0.0))
                    {
                        continue;
                    }

                    OffsetPlannedCells += 1;
                    OffsetBcy += Metres * Area * Constants.M3_TO_CY;
                    if ((Grid != null) && IsEdge(Grid, Cell))
                    {
                        OffsetEdgeCells += 1;
                    }
                }

                foreach ((Int32 Bx, Int32 By) Cell in CurvedCells)
                {
                    if (OffsetCells.Contains(Cell))
                    {
                        continue;
                    }

                    if (!Depth.TryGetValue(Cell, out Double Metres) || !(Metres > 0.0))
                    {
                        continue;
                    }

                    CurvedPlannedCells += 1;
                    CurvedBcy += Metres * Area * Constants.M3_TO_CY;
                }
            }

            /// <summary>Writes the replacement account.</summary>
            /// <returns>The text of forward.txt.</returns>
            internal String Format()
            {
                StringBuilder Text = new StringBuilder();
                Text.AppendLine("wall_safe=on");
                Text.AppendLine("half_width_m=" + HalfWidthM.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("connector_segments=" + ConnectorSegments.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("early_turn_segments=" + EarlyTurnSegments.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("offset_segments=" + OffsetSegments.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("offset_cells=" + OffsetPlannedCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("offset_edge_cells=" + OffsetEdgeCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("offset_bcy=" + OffsetBcy.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("offset_geometric_cells=" + OffsetCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("curved_cells=" + CurvedPlannedCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("curved_bcy=" + CurvedBcy.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("curved_geometric_cells=" + CurvedCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("withheld_cells=" + WithheldCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("warnings=" + Warnings.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("searches=" + Searches.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("expansions=" + Expansions.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("search_seconds=" + SearchSeconds.ToString("0.###", CultureInfo.InvariantCulture));
                Text.AppendLine("baseline_det_h=" + BaselineDetHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("published_det_h=" + PublishedDetHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("connector_det_h=" + ConnectorDetHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("early_det_h=" + EarlyDetHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("offset_det_h=" + OffsetDetHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("connector_sched_h=" + ConnectorSchedHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("early_sched_h=" + EarlySchedHours.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("offset_sched_h=" + OffsetSchedHours.ToString("0.######", CultureInfo.InvariantCulture));
                foreach (Change Change in Changes)
                {
                    if (Change.CurrentLengthM + 0.5 < Change.OriginalLengthM)
                    {
                        Text.AppendLine(String.Format(
                            CultureInfo.InvariantCulture,
                            "shorter {0} route {1} {2} {3:F1} m to {4:F1} m",
                            Change.Class,
                            Change.Segment.RouteNumber,
                            Change.Segment.Phase,
                            Change.OriginalLengthM,
                            Change.CurrentLengthM));
                    }
                }

                foreach (DrivabilityIssue Issue in Issues)
                {
                    Text.AppendLine(Issue.Warning);
                }

                return Text.ToString();
            }

            /// <summary>
            /// Rebuilds the uncovered cells from the blade-down changes that are still published.
            /// A cell the new lane still covers is not residue.
            /// </summary>
            /// <param name="Field">Valid-cell mask.</param>
            /// <param name="HalfM">Half the equipment width, in metres.</param>
            internal void RecomputeCells
                (
                Grid Field,
                Double HalfM
                )
            {
                OffsetCells.Clear();
                CurvedCells.Clear();
                foreach (Change Change in Changes)
                {
                    if (!IsBladeDown(Change.Segment))
                    {
                        continue;
                    }

                    HashSet<(Int32 Bx, Int32 By)> Before = Cover(Field, Change.Original, HalfM);
                    HashSet<(Int32 Bx, Int32 By)> After = Cover(Field, Change.Segment.Points, HalfM);
                    HashSet<(Int32 Bx, Int32 By)> Target = Change.Class == ChangeClass.EarlyTurn
                        ? CurvedCells
                        : OffsetCells;
                    foreach ((Int32 Bx, Int32 By) Cell in Before)
                    {
                        if (!After.Contains(Cell))
                        {
                            Target.Add(Cell);
                        }
                    }
                }
            }

            /// <summary>Rebuilds the withheld set as the offset cells plus the curved cells.</summary>
            internal void RebuildWithheld()
            {
                WithheldCells.Clear();
                foreach ((Int32 Bx, Int32 By) Cell in OffsetCells)
                {
                    WithheldCells.Add(Cell);
                }

                foreach ((Int32 Bx, Int32 By) Cell in CurvedCells)
                {
                    WithheldCells.Add(Cell);
                }
            }

            /// <summary>Finds the change for a segment.</summary>
            /// <param name="Segment">Segment.</param>
            /// <returns>The change, or null.</returns>
            private Change? Find
                (
                LifecyclePlanner.Segment Segment
                )
            {
                for (Int32 Index = 0; Index < Changes.Count; Index += 1)
                {
                    if (ReferenceEquals(Changes[Index].Segment, Segment))
                    {
                        return Changes[Index];
                    }
                }

                return null;
            }

            /// <summary>Adjusts a class counter.</summary>
            /// <param name="Class">Which class.</param>
            /// <param name="Sign">+1 or -1.</param>
            private void Count
                (
                ChangeClass Class,
                Int32 Sign
                )
            {
                if (Class == ChangeClass.Connector)
                {
                    ConnectorSegments += Sign;
                }
                else if (Class == ChangeClass.EarlyTurn)
                {
                    EarlyTurnSegments += Sign;
                }
                else
                {
                    OffsetSegments += Sign;
                }
            }

            /// <summary>The changes of one class.</summary>
            /// <param name="Class">Which class.</param>
            /// <returns>The matching changes.</returns>
            private List<Change> OfClass
                (
                ChangeClass Class
                )
            {
                List<Change> Found = new List<Change>();
                foreach (Change Change in Changes)
                {
                    if (Change.Class == Class)
                    {
                        Found.Add(Change);
                    }
                }

                return Found;
            }

            /// <summary>
            /// Times the lifecycle with the given changes temporarily put back to their originals.
            /// The live points are restored before this returns.
            /// </summary>
            /// <param name="Lifecycle">Published lifecycle.</param>
            /// <param name="Options">Timing speeds.</param>
            /// <param name="Restored">Changes to put back for this timing.</param>
            /// <param name="ScheduledHours">Scheduled hours of that timing.</param>
            /// <returns>Deterministic hours.</returns>
            private static Double HoursOf
                (
                LifecyclePlanner.Result Lifecycle,
                GuidanceTiming.Options Options,
                List<Change> Restored,
                out Double ScheduledHours
                )
            {
                foreach (Change Change in Restored)
                {
                    ReplacePoints(Change.Segment, Change.Original);
                }

                // The lifecycle distance was measured on the published centreline.
                // Timing rejects a pass whose length does not match that figure.
                Double SavedDistanceM = Lifecycle.DistanceM;
                Lifecycle.DistanceM = LifecyclePlanner.TotalDistance(Lifecycle.Segments);
                GuidanceTiming.Result Timing;
                try
                {
                    Timing = GuidanceTiming.Estimate(Lifecycle, Options);
                }
                finally
                {
                    foreach (Change Change in Restored)
                    {
                        ReplacePoints(Change.Segment, Change.Current);
                    }

                    Lifecycle.DistanceM = SavedDistanceM;
                }

                ScheduledHours = Timing.TotalSeconds / Constants.SECONDS_PER_HOUR;
                return (Timing.MotionSeconds + Timing.EventSeconds) / Constants.SECONDS_PER_HOUR;
            }

            /// <summary>Adds haul depth into a cell map. Later passes add.</summary>
            /// <param name="Depth">Depth by cell, in metres.</param>
            /// <param name="Cells">Haul cells. Null is ignored.</param>
            private static void AddDepth
                (
                Dictionary<(Int32 Bx, Int32 By), Double> Depth,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells
                )
            {
                if (Cells == null)
                {
                    return;
                }

                for (Int32 Index = 0; Index < Cells.Count; Index += 1)
                {
                    (Int32 Bx, Int32 By) Cell = Cells[Index].Cell;
                    Depth.TryGetValue(Cell, out Double Have);
                    Depth[Cell] = Have + Math.Max(0.0, Cells[Index].DepthM);
                }
            }

            /// <summary>True when a valid cell has a missing orthogonal neighbor.</summary>
            /// <param name="Grid">Mask.</param>
            /// <param name="Cell">Cell index.</param>
            /// <returns>True on the edge of the mask.</returns>
            private static Boolean IsEdge
                (
                Grid Grid,
                (Int32 Bx, Int32 By) Cell
                )
            {
                (Int32 X, Int32 Y)[] Neighbors = new (Int32, Int32)[]
                {
                    (1, 0), (-1, 0), (0, 1), (0, -1),
                };
                foreach ((Int32 X, Int32 Y) Step in Neighbors)
                {
                    Int32 Bx = Cell.Bx + Step.X;
                    Int32 By = Cell.By + Step.Y;
                    if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height) || !Grid.Valid[By, Bx])
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>One replaced segment and the points it had before this stage.</summary>
            private sealed class Change
            {
                /// <summary>Initializes one change.</summary>
                /// <param name="Segment">The segment.</param>
                /// <param name="Class">Which decision.</param>
                /// <param name="Original">Points before this stage.</param>
                /// <param name="Current">Points after the replacement.</param>
                public Change
                    (
                    LifecyclePlanner.Segment Segment,
                    ChangeClass Class,
                    List<(Double X, Double Y)> Original,
                    List<(Double X, Double Y)> Current
                    )
                {
                    this.Segment = Segment;
                    this.Class = Class;
                    this.Original = Original;
                    this.Current = Current;
                }

                /// <summary>Gets the segment.</summary>
                public LifecyclePlanner.Segment Segment { get; }

                /// <summary>Gets or sets which decision last changed it.</summary>
                public ChangeClass Class { get; set; }

                /// <summary>Gets the points before this stage.</summary>
                public List<(Double X, Double Y)> Original { get; }

                /// <summary>Gets or sets the published points.</summary>
                public List<(Double X, Double Y)> Current { get; set; }

                /// <summary>Gets the original length in metres.</summary>
                public Double OriginalLengthM => PolylineLength(Original);

                /// <summary>Gets the published length in metres.</summary>
                public Double CurrentLengthM => PolylineLength(Current);
            }
        }
    }
}

using System.Globalization;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Keeps the published guidance inside the field when leaving is forbidden.
    /// The haul list is already fixed. This runs at the same stage as the join repair
    /// and only rewrites centreline geometry. A run that may leave the field is not touched.
    /// </summary>
    internal static class HardWallGuidance
    {
        /// <summary>
        /// Extra metres inside the half-width line.
        /// The boundary measure samples at 0.1 m and a point on a cell edge can fail the mask test.
        /// </summary>
        private const Double FOOTPRINT_MARGIN_M = 0.05;

        /// <summary>
        /// Same split the existing blade-down bend uses.
        /// Below this the lane runs along the wall. At or above it the lane runs toward the wall.
        /// </summary>
        private const Double APPROACH_DOT = 0.5;

        /// <summary>Operator heading limit, in radians. The transit planner already refuses a larger correction.</summary>
        private const Double OPERATOR_LIMIT_RAD = 30.0 * Math.PI / 180.0;

        /// <summary>Along-track step for the footprint test. Matches the boundary measure.</summary>
        private const Double CHECK_M = 0.1;

        /// <summary>
        /// Rewrites published guidance so the machine footprint stays in the mask.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order. Not changed when leaving is allowed.</param>
        /// <param name="RadiusM">Minimum turning radius in metres.</param>
        /// <param name="SpacingM">Sample spacing for a rebuilt connector.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="EquipmentWidthFt">Full blade width in feet. Zero uses 14 ft.</param>
        /// <returns>Null when this run may leave the field. Otherwise the cells and warnings.</returns>
        internal static Report? Apply
            (
            List<LifecyclePlanner.Segment> Segments,
            Double RadiusM,
            Double SpacingM,
            Grid Field,
            Double EquipmentWidthFt
            )
        {
            // Leave-on publishes the path the join repair already wrote.
            if (LeaveField.Allowed || (Segments == null) || (Field == null))
            {
                return null;
            }

            Double WidthFt = EquipmentWidthFt > 0.0 ? EquipmentWidthFt : 14.0;
            Double HalfM = WidthFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            Double RequiredM = HalfM + FOOTPRINT_MARGIN_M;
            Report Result = new Report(HalfM);
            if (!(RadiusM > 0.0) || (Segments.Count == 0))
            {
                return Result;
            }

            Double SampleM = (SpacingM > 0.0) && (SpacingM < 1.0) ? SpacingM : CHECK_M;
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                if (!IsBladeDown(Segments[Index].Phase))
                {
                    continue;
                }

                ReshapeLane(Segments, Index, Field, HalfM, RequiredM, RadiusM, Result);
            }

            TrimOutside(Segments, Field, HalfM, RequiredM, Result, Connectors: false);
            ReplaceConnectors(Segments, Field, HalfM, RequiredM, RadiusM, SampleM, Result);
            TrimOutside(Segments, Field, HalfM, RequiredM, Result, Connectors: true);
            DropCellsStillCovered(Segments, Field, HalfM, Result);
            return Result;
        }

        /// <summary>
        /// Offsets a lane that runs along a wall, then curves an end that runs into one.
        /// The lineup and the exit move with the lane so the join stays on the new end.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Index">Blade-down segment.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width, in metres.</param>
        /// <param name="RequiredM">Centreline clearance the footprint needs.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="Result">Cells the new geometry no longer covers.</param>
        private static void ReshapeLane
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM,
            Report Result
            )
        {
            LifecyclePlanner.Segment Work = Segments[Index];
            if ((Work.Points == null) || (Work.Points.Count < 2))
            {
                return;
            }

            Int32 Lineup = -1;
            if ((Index > 0) && IsLineupFor(Work.Phase, Segments[Index - 1].Phase))
            {
                Lineup = Index - 1;
            }

            Int32 Exit = -1;
            if ((Index + 1 < Segments.Count) && IsExitFor(Work.Phase, Segments[Index + 1].Phase))
            {
                Exit = Index + 1;
            }

            HashSet<(Int32 Bx, Int32 By)> Before = Cover(Field, Work.Points, HalfM);
            if (TryParallelShift(Segments, Lineup, Index, Exit, Field, HalfM, RequiredM))
            {
                HashSet<(Int32 Bx, Int32 By)> AfterShift = Cover(Field, Work.Points, HalfM);
                AddLost(Before, AfterShift, Result.OffsetCells);
                Before = AfterShift;
            }

            if (TryCurveEnd(Segments, Index, Exit, Field, HalfM, RequiredM, RadiusM))
            {
                HashSet<(Int32 Bx, Int32 By)> AfterCurve = Cover(Field, Work.Points, HalfM);
                AddLost(Before, AfterCurve, Result.CurvedCells);
            }
        }

        /// <summary>
        /// Shifts a lane, and a colinear lineup or exit, inward just enough for the footprint.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Lineup">Lineup index, or -1.</param>
        /// <param name="Work">Blade-down index.</param>
        /// <param name="Exit">Exit index, or -1.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <returns>True when the centreline moved.</returns>
        private static Boolean TryParallelShift
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Lineup,
            Int32 Work,
            Int32 Exit,
            Grid Field,
            Double HalfM,
            Double RequiredM
            )
        {
            List<(Double X, Double Y)> Points = Segments[Work].Points;
            Double InX = 0.0;
            Double InY = 0.0;
            Int32 Votes = 0;
            Double Needed = 0.0;
            foreach ((Double X, Double Y, Double Heading) Sample in Samples(Points, 0.5))
            {
                Double Clear = Clearance(Field, Sample.X, Sample.Y, RequiredM, out Double OutX, out Double OutY);
                if (Clear >= RequiredM)
                {
                    continue;
                }

                Double ForwardX = Math.Cos(Sample.Heading);
                Double ForwardY = Math.Sin(Sample.Heading);
                Double Approach = (ForwardX * OutX) + (ForwardY * OutY);
                // A head-on end is a curve, not a sideways shift of the whole lane.
                if (Math.Abs(Approach) >= APPROACH_DOT)
                {
                    continue;
                }

                InX += -OutX;
                InY += -OutY;
                Votes += 1;
                Double Deficit = RequiredM - Math.Max(0.0, Clear);
                if (Deficit > Needed)
                {
                    Needed = Deficit;
                }
            }

            if ((Votes == 0) || (Needed <= 0.02))
            {
                return false;
            }

            Double Scale = Math.Sqrt((InX * InX) + (InY * InY));
            if (!(Scale > 1e-6))
            {
                return false;
            }

            InX /= Scale;
            InY /= Scale;
            Double Lo = 0.0;
            Double Hi = Needed + HalfM;
            Double Best = 0.0;
            for (Int32 Step = 0; Step < 12; Step += 1)
            {
                Double Mid = (Lo + Hi) * Constants.HALF_SCALE;
                if (ShiftFits(Segments, Lineup, Work, Exit, Field, HalfM, RequiredM, InX, InY, Mid))
                {
                    Best = Mid;
                    Hi = Mid;
                }
                else
                {
                    Lo = Mid;
                }
            }

            if (Best <= 0.02)
            {
                return false;
            }

            // Just enough: the smallest shift the search found that clears the footprint.
            ApplyShift(Segments, Lineup, Work, Exit, InX * Best, InY * Best);
            return true;
        }

        /// <summary>
        /// True when shifting the lane and its colinear straights by this distance clears the footprint.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Lineup">Lineup index, or -1.</param>
        /// <param name="Work">Blade-down index.</param>
        /// <param name="Exit">Exit index, or -1.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="InX">Inward unit easting.</param>
        /// <param name="InY">Inward unit northing.</param>
        /// <param name="DistanceM">Shift in metres.</param>
        /// <returns>False when any shifted piece still sticks out.</returns>
        private static Boolean ShiftFits
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Lineup,
            Int32 Work,
            Int32 Exit,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double InX,
            Double InY,
            Double DistanceM
            )
        {
            if (!ChainFits(Segments[Work].Points, Field, HalfM, RequiredM, InX, InY, DistanceM))
            {
                return false;
            }

            if ((Lineup >= 0) && Colinear(Segments[Lineup].Points, Segments[Work].Points)
                && !ChainFits(Segments[Lineup].Points, Field, HalfM, RequiredM, InX, InY, DistanceM))
            {
                return false;
            }

            if ((Exit >= 0) && Colinear(Segments[Work].Points, Segments[Exit].Points)
                && !ChainFits(Segments[Exit].Points, Field, HalfM, RequiredM, InX, InY, DistanceM))
            {
                return false;
            }

            return true;
        }

        /// <summary>True when one shifted polyline keeps the footprint in the mask.</summary>
        /// <param name="Points">Centreline before the shift.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="InX">Inward unit easting.</param>
        /// <param name="InY">Inward unit northing.</param>
        /// <param name="DistanceM">Shift in metres.</param>
        /// <returns>False when the shifted footprint leaves.</returns>
        private static Boolean ChainFits
            (
            List<(Double X, Double Y)> Points,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double InX,
            Double InY,
            Double DistanceM
            )
        {
            List<(Double X, Double Y)> Moved = new List<(Double X, Double Y)>(Points.Count);
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                Moved.Add((
                    Points[Index].X + (InX * DistanceM),
                    Points[Index].Y + (InY * DistanceM)));
            }

            return FootprintOk(Field, Moved, HalfM, RequiredM);
        }

        /// <summary>Writes a shift onto the lane and any colinear lineup or exit.</summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Lineup">Lineup index, or -1.</param>
        /// <param name="Work">Blade-down index.</param>
        /// <param name="Exit">Exit index, or -1.</param>
        /// <param name="Dx">Easting shift in metres.</param>
        /// <param name="Dy">Northing shift in metres.</param>
        private static void ApplyShift
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Lineup,
            Int32 Work,
            Int32 Exit,
            Double Dx,
            Double Dy
            )
        {
            ShiftList(Segments[Work].Points, Dx, Dy);
            if ((Lineup >= 0) && Colinear(Segments[Lineup].Points, Segments[Work].Points))
            {
                ShiftList(Segments[Lineup].Points, Dx, Dy);
            }
            else if (Lineup >= 0)
            {
                // The lineup is not along the lane. Only the shared end moves, so the join stays put.
                List<(Double X, Double Y)> Line = Segments[Lineup].Points;
                if (Line.Count > 0)
                {
                    Line[Line.Count - 1] = Segments[Work].Points[0];
                }
            }

            if ((Exit >= 0) && Colinear(Segments[Work].Points, Segments[Exit].Points))
            {
                ShiftList(Segments[Exit].Points, Dx, Dy);
            }
            else if ((Exit >= 0) && (Segments[Exit].Points.Count > 0))
            {
                List<(Double X, Double Y)> Line = Segments[Work].Points;
                Segments[Exit].Points[0] = Line[Line.Count - 1];
            }
        }

        /// <summary>Adds one vector to every point.</summary>
        /// <param name="Points">Centreline. Updated in place.</param>
        /// <param name="Dx">Easting.</param>
        /// <param name="Dy">Northing.</param>
        private static void ShiftList
            (
            List<(Double X, Double Y)> Points,
            Double Dx,
            Double Dy
            )
        {
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                Points[Index] = (Points[Index].X + Dx, Points[Index].Y + Dy);
            }
        }

        /// <summary>
        /// Replaces the end of a blade-down lane with a turning-circle arc when the lane runs into a wall.
        /// The exit, when there is one, leaves on the arc's heading and stays inside.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Work">Blade-down index.</param>
        /// <param name="Exit">Exit index, or -1.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <returns>True when the end moved.</returns>
        private static Boolean TryCurveEnd
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Work,
            Int32 Exit,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM
            )
        {
            List<(Double X, Double Y)> Points = Segments[Work].Points;
            if (!EndHeading(Points, out Double Heading, out _))
            {
                return false;
            }

            (Double X, Double Y) End = Points[Points.Count - 1];
            if (!ForwardWall(Field, End, Heading, RequiredM, RadiusM + HalfM + 1.0, out Double HitM, out Double OutX, out Double OutY))
            {
                return false;
            }

            Double ForwardX = Math.Cos(Heading);
            Double ForwardY = Math.Sin(Heading);
            Double Approach = (ForwardX * OutX) + (ForwardY * OutY);
            if (Approach < APPROACH_DOT)
            {
                return false;
            }

            Double Theta = Math.Asin(Math.Clamp(Approach, 0.0, 1.0));
            if (Theta < (2.0 * Math.PI / 180.0))
            {
                return false;
            }

            // Outward to the left means a right turn swings the nose back into the field.
            Double Cross = (ForwardX * OutY) - (ForwardY * OutX);
            DubinsConnector.PieceKind Kind = Cross > 0.0
                ? DubinsConnector.PieceKind.Right
                : DubinsConnector.PieceKind.Left;
            Double LengthM = PolylineLength(Points);
            Double Lo = 0.25;
            Double Hi = Math.Max(Lo, LengthM - 0.5);
            List<(Double X, Double Y)>? Best = null;
            Double BestShorten = Double.PositiveInfinity;
            for (Int32 Step = 0; Step < 14; Step += 1)
            {
                Double Shorten = (Lo + Hi) * Constants.HALF_SCALE;
                if (TryArc(Points, Shorten, Kind, Theta, RadiusM, Field, HalfM, RequiredM, out List<(Double X, Double Y)>? Curved))
                {
                    Best = Curved;
                    BestShorten = Shorten;
                    Hi = Shorten;
                }
                else
                {
                    Lo = Shorten;
                }
            }

            if ((Best == null) || !(BestShorten < Double.PositiveInfinity))
            {
                return false;
            }

            // Last moment: the smallest shorten whose arc stays inside.
            Points.Clear();
            Points.AddRange(Best);
            if ((Exit >= 0) && EndHeading(Points, out Double NewHeading, out _))
            {
                PlaceExit(Segments[Exit], Points[Points.Count - 1], NewHeading, Field, HalfM, RequiredM);
            }

            return true;
        }

        /// <summary>
        /// Builds the prefix plus one inward arc.
        /// </summary>
        /// <param name="Points">Lane before the curve.</param>
        /// <param name="ShortenM">Metres dropped from the end.</param>
        /// <param name="Kind">Left or right.</param>
        /// <param name="ThetaRad">Turn angle.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="Curved">The lane with the arc, when it fits.</param>
        /// <returns>False when the arc or the prefix leaves the footprint.</returns>
        private static Boolean TryArc
            (
            List<(Double X, Double Y)> Points,
            Double ShortenM,
            DubinsConnector.PieceKind Kind,
            Double ThetaRad,
            Double RadiusM,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            out List<(Double X, Double Y)>? Curved
            )
        {
            Curved = null;
            if (!CutBack(Points, ShortenM, out List<(Double X, Double Y)> Prefix, out Double Heading))
            {
                return false;
            }

            Double ArcLength = RadiusM * ThetaRad;
            (Double X, Double Y) Joint = Prefix[Prefix.Count - 1];
            DubinsConnector.Pose Cursor = new DubinsConnector.Pose(Joint.X, Joint.Y, Heading);
            List<(Double X, Double Y)> Line = new List<(Double X, Double Y)>(Prefix);
            Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(ArcLength / CHECK_M));
            for (Int32 Step = 1; Step <= Steps; Step += 1)
            {
                DubinsConnector.Pose At = DubinsConnector.Advance(Cursor, Kind, ArcLength * Step / Steps, RadiusM);
                Line.Add((At.X, At.Y));
            }

            if (!FootprintOk(Field, Line, HalfM, RequiredM))
            {
                return false;
            }

            Curved = Line;
            return true;
        }

        /// <summary>
        /// Writes a short exit on the new heading, no longer than the old one, and inside the footprint.
        /// </summary>
        /// <param name="Exit">Exit segment.</param>
        /// <param name="Start">New start, the end of the arc.</param>
        /// <param name="Heading">Departure heading in radians.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        private static void PlaceExit
            (
            LifecyclePlanner.Segment Exit,
            (Double X, Double Y) Start,
            Double Heading,
            Grid Field,
            Double HalfM,
            Double RequiredM
            )
        {
            Double Cap = PolylineLength(Exit.Points);
            if (Cap < 0.25)
            {
                Cap = 0.25;
            }

            Double Room = 0.0;
            Double Step = 0.25;
            while ((Room + Step) <= (Cap + 1e-6))
            {
                Double Next = Math.Min(Cap, Room + Step);
                (Double X, Double Y) At = (
                    Start.X + (Math.Cos(Heading) * Next),
                    Start.Y + (Math.Sin(Heading) * Next));
                List<(Double X, Double Y)> Trial = new List<(Double X, Double Y)>
                {
                    Start,
                    At,
                };
                if (!FootprintOk(Field, Trial, HalfM, RequiredM))
                {
                    break;
                }

                Room = Next;
            }

            Exit.Points.Clear();
            Exit.Points.Add(Start);
            if (Room >= 0.2)
            {
                Exit.Points.Add((
                    Start.X + (Math.Cos(Heading) * Room),
                    Start.Y + (Math.Sin(Heading) * Room)));
            }
            else
            {
                Exit.Points.Add(Start);
            }
        }

        /// <summary>
        /// Drops a prefix or a suffix that still sticks out.
        /// A middle that sticks out ends the published piece there. The rest is not drawn.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="Result">Cells a trimmed blade-down lane no longer covers.</param>
        /// <param name="Connectors">True trims connectors. False trims everything else.</param>
        private static void TrimOutside
            (
            List<LifecyclePlanner.Segment> Segments,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Report Result,
            Boolean Connectors
            )
        {
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Segments[Index];
                Boolean Connector = IsConnector(Segment.Phase);
                if (Connector != Connectors)
                {
                    continue;
                }

                if ((Segment.Points == null) || (Segment.Points.Count == 0))
                {
                    continue;
                }

                if (MeasureOk(Field, Segment.Points, HalfM))
                {
                    continue;
                }

                HashSet<(Int32 Bx, Int32 By)> Before = IsBladeDown(Segment.Phase)
                    ? Cover(Field, Segment.Points, HalfM)
                    : new HashSet<(Int32 Bx, Int32 By)>();
                (Double X, Double Y) OriginalEnd = Segment.Points[Segment.Points.Count - 1];
                List<(Double X, Double Y)> Kept = LongestInsidePrefix(Segment.Points, Field, HalfM, RequiredM);
                if (Connectors && ((Kept.Count == 0) || !Near(Kept[Kept.Count - 1], OriginalEnd)))
                {
                    // The inside prefix does not reach the next anchor. Drawing it would leave a gap.
                    Int32 Route = Segment.RouteNumber;
                    (Double X, Double Y) At = Segment.Points[0];
                    Segments.RemoveAt(Index);
                    Result.Warnings += 1;
                    Result.Issues.Add(new DrivabilityIssue(
                        Route,
                        String.Format(
                            CultureInfo.InvariantCulture,
                            "Route {0} is not drivable: no forward path stays inside the field at {1:F1}, {2:F1} (the connector cannot reach the next anchor).",
                            Route,
                            At.X,
                            At.Y)));
                    Index -= 1;
                    continue;
                }

                if (Kept.Count == 0)
                {
                    // A pose with no legal neighbour is not drawn outside. Pull it to the nearest inside point.
                    (Double X, Double Y) Pulled = NearestInside(Field, Segment.Points[0], RequiredM, HalfM * 4.0);
                    if (!PointOk(Field, Pulled.X, Pulled.Y, RequiredM))
                    {
                        // The footprint does not fit anywhere near this piece. Leave it off the drawing.
                        Int32 Route = Segment.RouteNumber;
                        (Double X, Double Y) At = Segment.Points[0];
                        if (Before.Count > 0)
                        {
                            AddLost(Before, new HashSet<(Int32 Bx, Int32 By)>(), Result.ClippedCells);
                        }

                        Segments.RemoveAt(Index);
                        Result.Warnings += 1;
                        Result.Issues.Add(new DrivabilityIssue(
                            Route,
                            String.Format(
                                CultureInfo.InvariantCulture,
                                "Route {0} is not drivable: no forward path stays inside the field at {1:F1}, {2:F1} (the footprint does not fit).",
                                Route,
                                At.X,
                                At.Y)));
                        Index -= 1;
                        continue;
                    }

                    Kept.Add(Pulled);
                    if (Segment.Points.Count > 1)
                    {
                        Kept.Add(Pulled);
                    }
                }

                Segment.Points.Clear();
                Segment.Points.AddRange(Kept);
                if (Before.Count > 0)
                {
                    AddLost(Before, Cover(Field, Segment.Points, HalfM), Result.ClippedCells);
                }
            }
        }

        /// <summary>
        /// Rebuilds blade-up connectors that leave the footprint or no longer meet their anchors.
        /// An in-field manual assist is kept. Anything else outside is not drawn, and a warning is recorded.
        /// </summary>
        /// <param name="Segments">Lifecycle. Updated in place.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="SpacingM">Connector sample spacing.</param>
        /// <param name="Result">Assists and warnings.</param>
        private static void ReplaceConnectors
            (
            List<LifecyclePlanner.Segment> Segments,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM,
            Double SpacingM,
            Report Result
            )
        {
            Int32 Index = 0;
            Int32 Seen = 0;
            while (Index < Segments.Count)
            {
                if (!IsConnector(Segments[Index].Phase))
                {
                    Index += 1;
                    continue;
                }

                Int32 End = Index;
                while ((End < Segments.Count) && IsConnector(Segments[End].Phase))
                {
                    End += 1;
                }

                Int32 Added = KeepOrReplace(
                    Segments,
                    Index,
                    End,
                    Field,
                    HalfM,
                    RequiredM,
                    RadiusM,
                    SpacingM,
                    Result);
                Seen += 1;
                if ((Seen % 50) == 0)
                {
                    Console.WriteLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "Hard wall connectors {0}.",
                        Seen));
                }

                // A removed span leaves the next segment at this index. An inserted span is skipped.
                Index += Added;
            }
        }

        /// <summary>
        /// Leaves a connector span that already meets its anchors inside the footprint.
        /// Otherwise tries the hard-wall join, an in-field Dubins word, then the transit planner
        /// with exterior curves refused.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First connector index.</param>
        /// <param name="End">Index after the last connector.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="SpacingM">Sample spacing.</param>
        /// <param name="Result">Assists and warnings.</param>
        /// <returns>How many segments now occupy the span.</returns>
        private static Int32 KeepOrReplace
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            Int32 End,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM,
            Double SpacingM,
            Report Result
            )
        {
            Int32 Count = End - Start;
            if ((Start <= 0) || (End >= Segments.Count))
            {
                return Count;
            }

            LifecyclePlanner.Segment Left = Segments[Start - 1];
            LifecyclePlanner.Segment Right = Segments[End];
            Boolean HaveLeave = PoseAtEnd(Left, out DubinsConnector.Pose Leave)
                || BorrowHeading(Segments, Start - 1, AtEnd: true, out Leave);
            Boolean HaveArrive = PoseAtStart(Right, out DubinsConnector.Pose Arrive)
                || BorrowHeading(Segments, End, AtEnd: false, out Arrive);
            if (!HaveLeave || !HaveArrive)
            {
                // A stub anchor has no heading anywhere along the chain, so it cannot be rebuilt.
                // An outside span is still not left dangling off that stub.
                if (!EndsOnAnchors(Segments, Start, End, Left, Right)
                    || !SpanInside(Segments, Start, End, Field, HalfM, RequiredM))
                {
                    (Double X, Double Y) At = (Left.Points != null) && (Left.Points.Count > 0)
                        ? Left.Points[Left.Points.Count - 1]
                        : (0.0, 0.0);
                    WarnAndRemove(
                        Segments,
                        Start,
                        End,
                        Left.RouteNumber,
                        new DubinsConnector.Pose(At.X, At.Y, 0.0),
                        Result,
                        "an anchor has no heading");
                    return 0;
                }

                return Count;
            }

            if (!PointOk(Field, Leave.X, Leave.Y, RequiredM) || !PointOk(Field, Arrive.X, Arrive.Y, RequiredM))
            {
                WarnAndRemove(Segments, Start, End, Left.RouteNumber, Leave, Result, "an anchor is closer to the boundary than the footprint allows");
                return 0;
            }

            if (SpanMeets(Segments, Start, End, Leave, Arrive, Field, HalfM, RequiredM))
            {
                return Count;
            }

            List<LifecyclePlanner.Segment>? Built = BuildConnector(
                Leave,
                Arrive,
                Field,
                HalfM,
                RequiredM,
                RadiusM,
                SpacingM,
                Segments[Start],
                out String Reject);
            if (Built == null)
            {
                WarnAndRemove(
                    Segments,
                    Start,
                    End,
                    Left.RouteNumber,
                    Leave,
                    Result,
                    Reject);
                return 0;
            }

            Int32 Route = Left.RouteNumber != 0 ? Left.RouteNumber : Segments[Start].RouteNumber;
            Boolean Loaded = Segments[Start].Loaded;
            Segments.RemoveRange(Start, Count);
            for (Int32 Index = 0; Index < Built.Count; Index += 1)
            {
                Built[Index].RouteNumber = Route;
                Built[Index].Loaded = Loaded;
                if (Built[Index].Phase == LifecyclePlanner.Phase.ManualAssist)
                {
                    Result.ManualAssistsAdded += 1;
                }

                Segments.Insert(Start + Index, Built[Index]);
            }

            return Built.Count;
        }

        /// <summary>
        /// True when the span's first and last points are the two anchors.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First connector index.</param>
        /// <param name="End">Index after the last connector.</param>
        /// <param name="Left">Segment before the span.</param>
        /// <param name="Right">Segment after the span.</param>
        /// <returns>False when a connector end has come off its anchor.</returns>
        private static Boolean EndsOnAnchors
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            Int32 End,
            LifecyclePlanner.Segment Left,
            LifecyclePlanner.Segment Right
            )
        {
            if ((Left.Points == null) || (Left.Points.Count == 0) || (Right.Points == null) || (Right.Points.Count == 0))
            {
                return false;
            }

            if (!Flatten(Segments, Start, End, out List<(Double X, Double Y)> Flat))
            {
                return false;
            }

            return Near(Flat[0], Left.Points[Left.Points.Count - 1])
                && Near(Flat[Flat.Count - 1], Right.Points[0]);
        }

        /// <summary>
        /// True when the span stays inside the footprint and does not reverse.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First connector index.</param>
        /// <param name="End">Index after the last connector.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <returns>False when the span has to come out.</returns>
        private static Boolean SpanInside
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            Int32 End,
            Grid Field,
            Double HalfM,
            Double RequiredM
            )
        {
            if (!Flatten(Segments, Start, End, out List<(Double X, Double Y)> Flat))
            {
                return false;
            }

            return MeasureOk(Field, Flat, HalfM) && IsForward(Flat);
        }

        /// <summary>
        /// True when the centreline and both blade edges stay in the mask.
        /// This is the T12 boundary measure, without the extra inset used when a path is moved.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Points">Centreline.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <returns>False when the measure would count a sample outside.</returns>
        private static Boolean MeasureOk
            (
            Grid Field,
            IReadOnlyList<(Double X, Double Y)> Points,
            Double HalfM
            )
        {
            if ((Points == null) || (Points.Count == 0))
            {
                return true;
            }

            if (Points.Count == 1)
            {
                return Field.ContainsWorldXy(Points[0].X, Points[0].Y);
            }

            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                (Double X, Double Y) From = Points[Index - 1];
                (Double X, Double Y) To = Points[Index];
                Double Dx = To.X - From.X;
                Double Dy = To.Y - From.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length < 1e-9)
                {
                    if (!Field.ContainsWorldXy(From.X, From.Y))
                    {
                        return false;
                    }

                    continue;
                }

                Double Nx = -Dy / Length;
                Double Ny = Dx / Length;
                Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Length / CHECK_M));
                for (Int32 Step = 0; Step <= Steps; Step += 1)
                {
                    Double T = (Double)Step / Steps;
                    Double X = From.X + (Dx * T);
                    Double Y = From.Y + (Dy * T);
                    if (!Field.ContainsWorldXy(X, Y)
                        || !Field.ContainsWorldXy(X + (Nx * HalfM), Y + (Ny * HalfM))
                        || !Field.ContainsWorldXy(X - (Nx * HalfM), Y - (Ny * HalfM)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Copies a connector span into one polyline.</summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First connector index.</param>
        /// <param name="End">Index after the last connector.</param>
        /// <param name="Flat">The polyline, when every piece meets the last.</param>
        /// <returns>False when a piece is empty or does not meet the previous piece.</returns>
        private static Boolean Flatten
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            Int32 End,
            out List<(Double X, Double Y)> Flat
            )
        {
            Flat = new List<(Double X, Double Y)>();
            for (Int32 Index = Start; Index < End; Index += 1)
            {
                List<(Double X, Double Y)> Points = Segments[Index].Points;
                if ((Points == null) || (Points.Count == 0))
                {
                    return false;
                }

                if ((Flat.Count > 0) && !Near(Flat[Flat.Count - 1], Points[0]))
                {
                    return false;
                }

                if (Flat.Count == 0)
                {
                    Flat.AddRange(Points);
                }
                else
                {
                    for (Int32 Point = 1; Point < Points.Count; Point += 1)
                    {
                        Flat.Add(Points[Point]);
                    }
                }
            }

            return Flat.Count >= 2;
        }

        /// <summary>
        /// True when the existing span meets both poses, stays inside, and does not reverse.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First connector index.</param>
        /// <param name="End">Index after the last connector.</param>
        /// <param name="Leave">Required start pose.</param>
        /// <param name="Arrive">Required end pose.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <returns>False when the span has to be rebuilt.</returns>
        private static Boolean SpanMeets
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            Int32 End,
            DubinsConnector.Pose Leave,
            DubinsConnector.Pose Arrive,
            Grid Field,
            Double HalfM,
            Double RequiredM
            )
        {
            if (!Flatten(Segments, Start, End, out List<(Double X, Double Y)> Flat))
            {
                return false;
            }

            if (!Near(Flat[0], (Leave.X, Leave.Y)) || !Near(Flat[Flat.Count - 1], (Arrive.X, Arrive.Y)))
            {
                return false;
            }

            // The boundary measure decides whether an existing join is already legal.
            return MeasureOk(Field, Flat, HalfM) && IsForward(Flat);
        }

        /// <summary>
        /// Tries the hard-wall join, then an inset Dubins word, then the transit planner without an exterior curve.
        /// </summary>
        /// <param name="Leave">Start pose.</param>
        /// <param name="Arrive">End pose.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="SpacingM">Sample spacing.</param>
        /// <param name="Sample">Connector being replaced. Supplies the phase when the replacement is not an assist.</param>
        /// <param name="Reject">Why no candidate was published. Empty when one was.</param>
        /// <returns>Null when every candidate leaves, reverses, or breaks the 30 degree limit.</returns>
        private static List<LifecyclePlanner.Segment>? BuildConnector
            (
            DubinsConnector.Pose Leave,
            DubinsConnector.Pose Arrive,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM,
            Double SpacingM,
            LifecyclePlanner.Segment Sample,
            out String Reject
            )
        {
            Reject = String.Empty;
            List<String> Notes = new List<String>();
            List<(Double X, Double Y)>? Joined = LifecycleJoinRepair.TryHardWall(Leave, Arrive, RadiusM, Field);
            if (Accept(Joined, Leave, Arrive, Field, HalfM, RequiredM, RadiusM, out String Why))
            {
                return new List<LifecyclePlanner.Segment>
                {
                    new LifecyclePlanner.Segment(Sample.Phase, false, Joined!, Sample.Loaded),
                };
            }

            Notes.Add("hard-wall " + Why);
            DubinsConnector.Path Word = DubinsConnector.Connect(
                Leave,
                Arrive,
                RadiusM,
                (X, Y) => PointOk(Field, X, Y, RequiredM));
            if (!Word.Outside)
            {
                List<(Double X, Double Y)> Dubins = SampleDubins(Word, Leave, Arrive, RadiusM, SpacingM);
                if (Accept(Dubins, Leave, Arrive, Field, HalfM, RequiredM, RadiusM, out Why))
                {
                    return new List<LifecyclePlanner.Segment>
                    {
                        new LifecyclePlanner.Segment(Sample.Phase, false, Dubins, Sample.Loaded),
                    };
                }

                Notes.Add("dubins " + Why);
            }
            else
            {
                Notes.Add("dubins outside");
            }

            ConnectorPlanner.Pose Start = new ConnectorPlanner.Pose(Leave.X, Leave.Y, Compass(Leave.HeadingRad));
            ConnectorPlanner.Pose End = new ConnectorPlanner.Pose(Arrive.X, Arrive.Y, Compass(Arrive.HeadingRad));
            ConnectorPlanner.Result Direct = ConnectorPlanner.Connect(Start, End, RadiusM, SpacingM, Field);
            if (Direct.Success && Accept(Direct.Points, Leave, Arrive, Field, HalfM, RequiredM, RadiusM, out Why))
            {
                return new List<LifecyclePlanner.Segment>
                {
                    new LifecyclePlanner.Segment(Sample.Phase, false, Direct.Points, Sample.Loaded),
                };
            }

            Notes.Add(Direct.Success ? "connector " + Why : "connector " + Direct.FailureReason);
            TransitPlanner.Result Transit = ConnectTransit(Start, End, RadiusM, SpacingM, Field, Detour: false);
            List<LifecyclePlanner.Segment>? FromTransit = TransitSegments(
                Transit, Sample, Field, HalfM, RequiredM, RadiusM, Leave, Arrive, out Why);
            if (FromTransit != null)
            {
                return FromTransit;
            }

            Notes.Add("transit " + Why);
            Transit = ConnectTransit(Start, End, RadiusM, SpacingM, Field, Detour: true);
            FromTransit = TransitSegments(
                Transit, Sample, Field, HalfM, RequiredM, RadiusM, Leave, Arrive, out Why);
            if (FromTransit == null)
            {
                Notes.Add("detour " + Why);
                Reject = ShortReject(Notes);
            }

            return FromTransit;
        }

        /// <summary>
        /// Calls the transit planner and refuses the one-cell exterior curve.
        /// </summary>
        /// <param name="Start">Start pose.</param>
        /// <param name="End">End pose.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="SpacingM">Sample spacing.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Detour">True when the forward search may leave the short automatic curve.</param>
        /// <returns>The planner result. An exterior mode is not a success for this pass.</returns>
        private static TransitPlanner.Result ConnectTransit
            (
            ConnectorPlanner.Pose Start,
            ConnectorPlanner.Pose End,
            Double RadiusM,
            Double SpacingM,
            Grid Field,
            Boolean Detour
            )
        {
            return TransitPlanner.Connect(
                Start,
                End,
                RadiusM,
                SpacingM,
                Field,
                AllowManualAssist: true,
                EdgeAllowanceM: Field.GridSizeM,
                AllowForwardDetour: Detour,
                RefuseExteriorCurves: true);
        }

        /// <summary>
        /// Turns a transit result into segments when it stays inside, drives forward, and respects the operator limit.
        /// </summary>
        /// <param name="Transit">Planner result.</param>
        /// <param name="Sample">Phase and load of the span being replaced.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="Leave">Required start pose.</param>
        /// <param name="Arrive">Required end pose.</param>
        /// <param name="Why">Why the transit was refused. Empty when it is used.</param>
        /// <returns>Null when the result is not a legal inside path.</returns>
        private static List<LifecyclePlanner.Segment>? TransitSegments
            (
            TransitPlanner.Result Transit,
            LifecyclePlanner.Segment Sample,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM,
            DubinsConnector.Pose Leave,
            DubinsConnector.Pose Arrive,
            out String Why
            )
        {
            Why = String.Empty;
            if ((Transit == null) || !Transit.Success || Transit.LeavesField)
            {
                Why = (Transit == null) ? "none" : (Transit.FailureReason ?? "leaves");
                return null;
            }

            if ((Transit.Mode != null) && Transit.Mode.StartsWith("EXTERIOR", StringComparison.Ordinal))
            {
                Why = Transit.Mode;
                return null;
            }

            if ((Transit.Mode != null) && Transit.Mode.StartsWith("REVERSE", StringComparison.Ordinal))
            {
                Why = Transit.Mode;
                return null;
            }

            if ((Transit.Legs != null) && (Transit.Legs.Count > 0))
            {
                List<LifecyclePlanner.Segment> Parts = new List<LifecyclePlanner.Segment>();
                List<(Double X, Double Y)> Flat = new List<(Double X, Double Y)>();
                foreach (TransitPlanner.Leg Leg in Transit.Legs)
                {
                    if ((Leg.Points == null) || (Leg.Points.Count < 2))
                    {
                        Why = "short leg";
                        return null;
                    }

                    LifecyclePlanner.Phase Phase = Leg.OperatorAlignmentRequired
                        ? LifecyclePlanner.Phase.ManualAssist
                        : Sample.Phase;
                    Parts.Add(new LifecyclePlanner.Segment(Phase, false, Leg.Points, Sample.Loaded));
                    if (Flat.Count == 0)
                    {
                        Flat.AddRange(Leg.Points);
                    }
                    else
                    {
                        for (Int32 Point = 1; Point < Leg.Points.Count; Point += 1)
                        {
                            Flat.Add(Leg.Points[Point]);
                        }
                    }
                }

                if (!Accept(Flat, Leave, Arrive, Field, HalfM, RequiredM, RadiusM, out Why))
                {
                    return null;
                }

                return Parts;
            }

            if (!Accept(Transit.Points, Leave, Arrive, Field, HalfM, RequiredM, RadiusM, out Why))
            {
                return null;
            }

            LifecyclePlanner.Phase One = Transit.OperatorAlignmentRequired
                ? LifecyclePlanner.Phase.ManualAssist
                : Sample.Phase;
            return new List<LifecyclePlanner.Segment>
            {
                new LifecyclePlanner.Segment(One, false, Transit.Points, Sample.Loaded),
            };
        }

        /// <summary>
        /// True when a centreline is inside the footprint, forward, within the operator limit, and not tighter than the radius.
        /// </summary>
        /// <param name="Points">Candidate centreline.</param>
        /// <param name="Leave">Required start pose.</param>
        /// <param name="Arrive">Required end pose.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="Why">The first reason the path was refused. Empty when it is accepted.</param>
        /// <returns>False when the path must not be published.</returns>
        private static Boolean Accept
            (
            List<(Double X, Double Y)>? Points,
            DubinsConnector.Pose Leave,
            DubinsConnector.Pose Arrive,
            Grid Field,
            Double HalfM,
            Double RequiredM,
            Double RadiusM,
            out String Why
            )
        {
            Why = String.Empty;
            if ((Points == null) || (Points.Count < 2))
            {
                Why = "empty";
                return false;
            }

            if (!IsForward(Points))
            {
                Why = "reverses";
                return false;
            }

            if (!FootprintOk(Field, Points, HalfM, RequiredM))
            {
                Why = "footprint";
                return false;
            }

            if (DrivabilityCheck.CurvatureExceedsLimit(Points, RadiusM))
            {
                Why = "curvature";
                return false;
            }

            // A replacement that does not land on both anchors is not a join.
            if (!Near(Points[0], (Leave.X, Leave.Y)) || !Near(Points[Points.Count - 1], (Arrive.X, Arrive.Y)))
            {
                Why = "ends";
                return false;
            }

            if (!StartHeading(Points, out Double PathStart) || !EndHeading(Points, out Double PathEnd, out _))
            {
                Why = "heading";
                return false;
            }

            // The published join has to pass the existing eight-degree check.
            // The thirty-degree operator limit still refuses a larger correction.
            Double StartError = Math.Abs(Wrap(PathStart - Leave.HeadingRad));
            Double EndError = Math.Abs(Wrap(PathEnd - Arrive.HeadingRad));
            if (DrivabilityCheck.HeadingJumpExceedsAllowance(Leave.HeadingRad, PathStart)
                || DrivabilityCheck.HeadingJumpExceedsAllowance(PathEnd, Arrive.HeadingRad))
            {
                Why = "join";
                return false;
            }

            if ((StartError > OPERATOR_LIMIT_RAD) || (EndError > OPERATOR_LIMIT_RAD))
            {
                Why = "operator";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Picks one short reason from the candidate notes.
        /// The warning names this reason. The notes themselves stay out of the message.
        /// </summary>
        /// <param name="Notes">Why each candidate was refused.</param>
        /// <returns>A reason the operator can read.</returns>
        private static String ShortReject
            (
            List<String> Notes
            )
        {
            foreach (String Note in Notes)
            {
                if ((Note.IndexOf("30", StringComparison.Ordinal) >= 0)
                    || (Note.IndexOf("operator", StringComparison.Ordinal) >= 0))
                {
                    return "the turn exceeds the 30 degree operator limit";
                }
            }

            foreach (String Note in Notes)
            {
                if (Note.IndexOf("footprint", StringComparison.Ordinal) >= 0)
                {
                    return "the footprint does not fit";
                }
            }

            return "no forward path stays inside";
        }

        /// <summary>Removes a connector span and records a warning that names the route and the location.</summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Start">First connector index.</param>
        /// <param name="End">Index after the last connector.</param>
        /// <param name="RouteNumber">1-based route.</param>
        /// <param name="At">Where the missing join starts.</param>
        /// <param name="Result">Warning list.</param>
        /// <param name="Reason">Why no inside path was published.</param>
        private static void WarnAndRemove
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Start,
            Int32 End,
            Int32 RouteNumber,
            DubinsConnector.Pose At,
            Report Result,
            String Reason
            )
        {
            Segments.RemoveRange(Start, End - Start);
            Result.Warnings += 1;
            Result.Issues.Add(new DrivabilityIssue(
                RouteNumber,
                String.Format(
                    CultureInfo.InvariantCulture,
                    "Route {0} is not drivable: no forward path stays inside the field at {1:F1}, {2:F1} ({3}).",
                    RouteNumber,
                    At.X,
                    At.Y,
                    Reason)));
        }

        /// <summary>Samples a Dubins word, forcing the published ends onto the anchors.</summary>
        /// <param name="Word">Chosen word.</param>
        /// <param name="Leave">Start pose.</param>
        /// <param name="Arrive">End pose.</param>
        /// <param name="RadiusM">Turning radius.</param>
        /// <param name="SpacingM">Sample spacing.</param>
        /// <returns>The centreline.</returns>
        private static List<(Double X, Double Y)> SampleDubins
            (
            DubinsConnector.Path Word,
            DubinsConnector.Pose Leave,
            DubinsConnector.Pose Arrive,
            Double RadiusM,
            Double SpacingM
            )
        {
            List<DubinsConnector.Pose> Poses = DubinsConnector.Sample(
                Leave,
                Word.Pieces,
                SpacingM > 0.0 ? SpacingM : CHECK_M,
                RadiusM,
                Arrive);
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>(Poses.Count);
            for (Int32 Index = 0; Index < Poses.Count; Index += 1)
            {
                Points.Add((Poses[Index].X, Poses[Index].Y));
            }

            if (Points.Count == 0)
            {
                Points.Add((Leave.X, Leave.Y));
                Points.Add((Arrive.X, Arrive.Y));
            }

            Points[0] = (Leave.X, Leave.Y);
            Points[Points.Count - 1] = (Arrive.X, Arrive.Y);
            return Points;
        }

        /// <summary>Removes uncovered cells that a remaining blade-down lane still reaches.</summary>
        /// <param name="Segments">Lifecycle after the rewrite.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="Result">Cell sets being filtered.</param>
        private static void DropCellsStillCovered
            (
            List<LifecyclePlanner.Segment> Segments,
            Grid Field,
            Double HalfM,
            Report Result
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Still = new HashSet<(Int32 Bx, Int32 By)>();
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                if (!IsBladeDown(Segments[Index].Phase))
                {
                    continue;
                }

                foreach ((Int32 Bx, Int32 By) Cell in Cover(Field, Segments[Index].Points, HalfM))
                {
                    Still.Add(Cell);
                }
            }

            Result.OffsetCells.ExceptWith(Still);
            Result.CurvedCells.ExceptWith(Still);
            Result.ClippedCells.ExceptWith(Still);
            Result.CurvedCells.ExceptWith(Result.OffsetCells);
            Result.ClippedCells.ExceptWith(Result.OffsetCells);
            Result.ClippedCells.ExceptWith(Result.CurvedCells);
            Result.RebuildWithheld();
        }

        /// <summary>True when both lateral offsets and the centreline clearance stay in the mask.</summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Points">Centreline.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <returns>False when the boundary measure would count this polyline outside.</returns>
        private static Boolean FootprintOk
            (
            Grid Field,
            IReadOnlyList<(Double X, Double Y)> Points,
            Double HalfM,
            Double RequiredM
            )
        {
            if ((Points == null) || (Points.Count == 0))
            {
                return true;
            }

            if (Points.Count == 1)
            {
                return PointOk(Field, Points[0].X, Points[0].Y, RequiredM);
            }

            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                (Double X, Double Y) From = Points[Index - 1];
                (Double X, Double Y) To = Points[Index];
                Double Dx = To.X - From.X;
                Double Dy = To.Y - From.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length < 1e-9)
                {
                    if (!PointOk(Field, From.X, From.Y, RequiredM))
                    {
                        return false;
                    }

                    continue;
                }

                Double Nx = -Dy / Length;
                Double Ny = Dx / Length;
                Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Length / CHECK_M));
                for (Int32 Step = 0; Step <= Steps; Step += 1)
                {
                    Double T = (Double)Step / Steps;
                    Double X = From.X + (Dx * T);
                    Double Y = From.Y + (Dy * T);
                    if (!PointOk(Field, X, Y, RequiredM))
                    {
                        return false;
                    }

                    if (!Field.ContainsWorldXy(X + (Nx * HalfM), Y + (Ny * HalfM))
                        || !Field.ContainsWorldXy(X - (Nx * HalfM), Y - (Ny * HalfM)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>True when the centreline is at least the required distance inside the mask.</summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <param name="RequiredM">Minimum clearance in metres.</param>
        /// <returns>False on or outside the inset.</returns>
        private static Boolean PointOk
            (
            Grid Field,
            Double X,
            Double Y,
            Double RequiredM
            )
        {
            return Clearance(Field, X, Y, RequiredM, out _, out _) >= (RequiredM - 1e-6);
        }

        /// <summary>
        /// Distance from a point to the outside of the mask.
        /// Negative when the point is already outside. The outward normal points toward that outside.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <param name="LookM">How far to search. A clear window returns at least this distance.</param>
        /// <param name="OutX">Outward unit easting. Zero when no boundary was found.</param>
        /// <param name="OutY">Outward unit northing.</param>
        /// <returns>Metres of clearance.</returns>
        private static Double Clearance
            (
            Grid Field,
            Double X,
            Double Y,
            Double LookM,
            out Double OutX,
            out Double OutY
            )
        {
            OutX = 0.0;
            OutY = 0.0;
            if (!Field.ContainsWorldXy(X, Y))
            {
                Double Outside = Field.MetresOutside(X, Y, out String Side);
                if (Side == "east")
                {
                    OutX = 1.0;
                }
                else if (Side == "west")
                {
                    OutX = -1.0;
                }
                else if (Side == "north")
                {
                    OutY = 1.0;
                }
                else if (Side == "south")
                {
                    OutY = -1.0;
                }

                return -Outside;
            }

            Double Cell = Field.GridSizeM;
            if (!(Cell > 0.0))
            {
                return 0.0;
            }

            Int32 Bx = (Int32)Math.Floor((X - Field.MinX) / Cell);
            Int32 By = (Int32)Math.Floor((Y - Field.MinY) / Cell);
            Int32 Span = (Int32)Math.Ceiling((LookM + Cell) / Cell) + 1;
            Double Best = Double.PositiveInfinity;
            Double BestX = X;
            Double BestY = Y;
            for (Int32 Dy = -Span; Dy <= Span; Dy += 1)
            {
                for (Int32 Dx = -Span; Dx <= Span; Dx += 1)
                {
                    Int32 Cx = Bx + Dx;
                    Int32 Cy = By + Dy;
                    Boolean Exterior = (Cx < 0) || (Cy < 0) || (Cx >= Field.Width) || (Cy >= Field.Height)
                        || !Field.Valid[Cy, Cx];
                    if (!Exterior)
                    {
                        continue;
                    }

                    Double X0 = Field.MinX + (Cx * Cell);
                    Double Y0 = Field.MinY + (Cy * Cell);
                    Double NearX = Math.Clamp(X, X0, X0 + Cell);
                    Double NearY = Math.Clamp(Y, Y0, Y0 + Cell);
                    Double GapX = X - NearX;
                    Double GapY = Y - NearY;
                    Double Distance = Math.Sqrt((GapX * GapX) + (GapY * GapY));
                    if (Distance < Best)
                    {
                        Best = Distance;
                        BestX = NearX;
                        BestY = NearY;
                    }
                }
            }

            if (Double.IsPositiveInfinity(Best))
            {
                return LookM + Cell;
            }

            Double Vx = BestX - X;
            Double Vy = BestY - Y;
            Double Norm = Math.Sqrt((Vx * Vx) + (Vy * Vy));
            if (Norm > 1e-9)
            {
                OutX = Vx / Norm;
                OutY = Vy / Norm;
            }

            return Best;
        }

        /// <summary>
        /// True when driving forward reaches the footprint wall within the look-ahead.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="From">Where the ray starts.</param>
        /// <param name="Heading">Ray heading in radians.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="LookM">How far to look.</param>
        /// <param name="HitM">Distance to the first tight point.</param>
        /// <param name="OutX">Outward unit easting at that point.</param>
        /// <param name="OutY">Outward unit northing at that point.</param>
        /// <returns>False when the ray stays clear.</returns>
        private static Boolean ForwardWall
            (
            Grid Field,
            (Double X, Double Y) From,
            Double Heading,
            Double RequiredM,
            Double LookM,
            out Double HitM,
            out Double OutX,
            out Double OutY
            )
        {
            HitM = 0.0;
            OutX = 0.0;
            OutY = 0.0;
            Double Step = 0.25;
            for (Double Distance = 0.0; Distance <= LookM + 1e-6; Distance += Step)
            {
                Double X = From.X + (Math.Cos(Heading) * Distance);
                Double Y = From.Y + (Math.Sin(Heading) * Distance);
                Double Clear = Clearance(Field, X, Y, RequiredM, out Double Nx, out Double Ny);
                if (Clear < RequiredM)
                {
                    HitM = Distance;
                    OutX = Nx;
                    OutY = Ny;
                    return true;
                }
            }

            return false;
        }

        /// <summary>Cells whose centres lie within the blade of a centreline.</summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Points">Centreline.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <returns>The covered cells. Empty when the line is missing.</returns>
        private static HashSet<(Int32 Bx, Int32 By)> Cover
            (
            Grid Field,
            IReadOnlyList<(Double X, Double Y)>? Points,
            Double HalfM
            )
        {
            HashSet<(Int32 Bx, Int32 By)> Cells = new HashSet<(Int32 Bx, Int32 By)>();
            if ((Points == null) || (Points.Count == 0) || !(Field.GridSizeM > 0.0))
            {
                return Cells;
            }

            Double MinX = Points[0].X;
            Double MaxX = MinX;
            Double MinY = Points[0].Y;
            Double MaxY = MinY;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                MinX = Math.Min(MinX, Points[Index].X);
                MaxX = Math.Max(MaxX, Points[Index].X);
                MinY = Math.Min(MinY, Points[Index].Y);
                MaxY = Math.Max(MaxY, Points[Index].Y);
            }

            Double Cell = Field.GridSizeM;
            Int32 X0 = (Int32)Math.Floor((MinX - HalfM - Field.MinX) / Cell);
            Int32 X1 = (Int32)Math.Floor((MaxX + HalfM - Field.MinX) / Cell);
            Int32 Y0 = (Int32)Math.Floor((MinY - HalfM - Field.MinY) / Cell);
            Int32 Y1 = (Int32)Math.Floor((MaxY + HalfM - Field.MinY) / Cell);
            X0 = Math.Max(0, X0);
            Y0 = Math.Max(0, Y0);
            X1 = Math.Min(Field.Width - 1, X1);
            Y1 = Math.Min(Field.Height - 1, Y1);
            Double Limit = HalfM * HalfM;
            for (Int32 By = Y0; By <= Y1; By += 1)
            {
                for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                {
                    if (!Field.Valid[By, Bx])
                    {
                        continue;
                    }

                    Double Cx = Field.MinX + ((Bx + Constants.HALF_SCALE) * Cell);
                    Double Cy = Field.MinY + ((By + Constants.HALF_SCALE) * Cell);
                    if (DistanceToLine(Cx, Cy, Points) <= Limit)
                    {
                        Cells.Add((Bx, By));
                    }
                }
            }

            return Cells;
        }

        /// <summary>Squared distance from a point to a polyline.</summary>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <param name="Points">Polyline.</param>
        /// <returns>Squared metres.</returns>
        private static Double DistanceToLine
            (
            Double X,
            Double Y,
            IReadOnlyList<(Double X, Double Y)> Points
            )
        {
            if (Points.Count == 1)
            {
                Double Dx = X - Points[0].X;
                Double Dy = Y - Points[0].Y;
                return (Dx * Dx) + (Dy * Dy);
            }

            Double Best = Double.PositiveInfinity;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Ax = Points[Index - 1].X;
                Double Ay = Points[Index - 1].Y;
                Double Bx = Points[Index].X - Ax;
                Double By = Points[Index].Y - Ay;
                Double Den = (Bx * Bx) + (By * By);
                Double T = Den < 1e-12 ? 0.0 : Math.Clamp((((X - Ax) * Bx) + ((Y - Ay) * By)) / Den, 0.0, 1.0);
                Double Dx = X - (Ax + (Bx * T));
                Double Dy = Y - (Ay + (By * T));
                Double Dist = (Dx * Dx) + (Dy * Dy);
                if (Dist < Best)
                {
                    Best = Dist;
                }
            }

            return Best;
        }

        /// <summary>Copies cells that were covered and no longer are.</summary>
        /// <param name="Before">Coverage before the edit.</param>
        /// <param name="After">Coverage after the edit.</param>
        /// <param name="Lost">Set that receives the difference.</param>
        private static void AddLost
            (
            HashSet<(Int32 Bx, Int32 By)> Before,
            HashSet<(Int32 Bx, Int32 By)> After,
            HashSet<(Int32 Bx, Int32 By)> Lost
            )
        {
            foreach ((Int32 Bx, Int32 By) Cell in Before)
            {
                if (!After.Contains(Cell))
                {
                    Lost.Add(Cell);
                }
            }
        }

        /// <summary>The longest prefix, after dropping an illegal start, whose pieces stay inside.</summary>
        /// <param name="Points">Original centreline.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="HalfM">Half the blade width.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <returns>The inside prefix. Empty when no vertex is inside.</returns>
        private static List<(Double X, Double Y)> LongestInsidePrefix
            (
            List<(Double X, Double Y)> Points,
            Grid Field,
            Double HalfM,
            Double RequiredM
            )
        {
            Int32 First = 0;
            while ((First < Points.Count) && !PointOk(Field, Points[First].X, Points[First].Y, RequiredM))
            {
                First += 1;
            }

            List<(Double X, Double Y)> Kept = new List<(Double X, Double Y)>();
            if (First >= Points.Count)
            {
                return Kept;
            }

            Kept.Add(Points[First]);
            for (Int32 Index = First + 1; Index < Points.Count; Index += 1)
            {
                List<(Double X, Double Y)> Trial = new List<(Double X, Double Y)>
                {
                    Kept[Kept.Count - 1],
                    Points[Index],
                };
                if (!FootprintOk(Field, Trial, HalfM, RequiredM))
                {
                    break;
                }

                Kept.Add(Points[Index]);
            }

            return Kept;
        }

        /// <summary>Nearest point at the required clearance, searching a growing ring.</summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="From">Point that failed.</param>
        /// <param name="RequiredM">Centreline clearance.</param>
        /// <param name="LimitM">Farthest search.</param>
        /// <returns>The nearest legal point, or <paramref name="From"/> when none exists.</returns>
        private static (Double X, Double Y) NearestInside
            (
            Grid Field,
            (Double X, Double Y) From,
            Double RequiredM,
            Double LimitM
            )
        {
            if (PointOk(Field, From.X, From.Y, RequiredM))
            {
                return From;
            }

            Double Best = Double.PositiveInfinity;
            (Double X, Double Y) Chosen = From;
            for (Double Ring = 0.25; Ring <= LimitM + 1e-6; Ring += 0.5)
            {
                for (Int32 Ray = 0; Ray < 16; Ray += 1)
                {
                    Double Angle = (Math.PI * 2.0 * Ray) / 16.0;
                    Double X = From.X + (Math.Cos(Angle) * Ring);
                    Double Y = From.Y + (Math.Sin(Angle) * Ring);
                    if (!PointOk(Field, X, Y, RequiredM))
                    {
                        continue;
                    }

                    if (Ring < Best)
                    {
                        Best = Ring;
                        Chosen = (X, Y);
                    }
                }

                if (Best < Double.PositiveInfinity)
                {
                    return Chosen;
                }
            }

            return From;
        }

        /// <summary>Samples a polyline with a heading on each piece.</summary>
        /// <param name="Points">Centreline.</param>
        /// <param name="StepM">Maximum gap.</param>
        /// <returns>Points and the piece heading.</returns>
        private static IEnumerable<(Double X, Double Y, Double Heading)> Samples
            (
            List<(Double X, Double Y)> Points,
            Double StepM
            )
        {
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length < 1e-9)
                {
                    continue;
                }

                Double Heading = Math.Atan2(Dy, Dx);
                Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Length / StepM));
                for (Int32 Step = 0; Step <= Steps; Step += 1)
                {
                    Double T = (Double)Step / Steps;
                    yield return (
                        Points[Index - 1].X + (Dx * T),
                        Points[Index - 1].Y + (Dy * T),
                        Heading);
                }
            }
        }

        /// <summary>True when successive pieces do not turn through a reversal.</summary>
        /// <param name="Points">Centreline.</param>
        /// <returns>False when a corner is 90 degrees or more.</returns>
        private static Boolean IsForward
            (
            List<(Double X, Double Y)> Points
            )
        {
            for (Int32 Index = 1; Index + 1 < Points.Count; Index += 1)
            {
                Double Ax = Points[Index].X - Points[Index - 1].X;
                Double Ay = Points[Index].Y - Points[Index - 1].Y;
                Double Bx = Points[Index + 1].X - Points[Index].X;
                Double By = Points[Index + 1].Y - Points[Index].Y;
                Double A2 = (Ax * Ax) + (Ay * Ay);
                Double B2 = (Bx * Bx) + (By * By);
                if ((A2 < 1e-8) || (B2 < 1e-8))
                {
                    continue;
                }

                if (((Ax * Bx) + (Ay * By)) <= 0.0)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>True when two straights share a heading closely enough to shift together.</summary>
        /// <param name="Left">First centreline.</param>
        /// <param name="Right">Second centreline.</param>
        /// <returns>False when either line has no heading or they differ by more than 20 degrees.</returns>
        private static Boolean Colinear
            (
            List<(Double X, Double Y)> Left,
            List<(Double X, Double Y)> Right
            )
        {
            if (!EndHeading(Left, out Double A, out _) || !StartHeading(Right, out Double B))
            {
                return false;
            }

            return Math.Abs(Wrap(A - B)) < (20.0 * Math.PI / 180.0);
        }

        /// <summary>Cuts a length off the end of a polyline.</summary>
        /// <param name="Points">Centreline.</param>
        /// <param name="DropM">Metres to remove.</param>
        /// <param name="Prefix">What remains, including the cut point.</param>
        /// <param name="Heading">Heading of the last remaining piece.</param>
        /// <returns>False when the drop consumes the line.</returns>
        private static Boolean CutBack
            (
            List<(Double X, Double Y)> Points,
            Double DropM,
            out List<(Double X, Double Y)> Prefix,
            out Double Heading
            )
        {
            Prefix = new List<(Double X, Double Y)>();
            Heading = 0.0;
            Double Left = DropM;
            Prefix.Add(Points[0]);
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                Double Remain = PolylineLength(Points) - DropM;
                // Walk from the start and stop when the kept length is used up.
                Double Kept = PolylineLength(Prefix);
                if ((Kept + Length) >= (Remain - 1e-6))
                {
                    Double Need = Math.Max(0.0, Remain - Kept);
                    Double T = Length < 1e-9 ? 0.0 : Need / Length;
                    Prefix.Add((
                        Points[Index - 1].X + (Dx * T),
                        Points[Index - 1].Y + (Dy * T)));
                    Heading = Math.Atan2(Dy, Dx);
                    Left = 0.0;
                    break;
                }

                Prefix.Add(Points[Index]);
            }

            return (Left <= 1e-6) && (Prefix.Count >= 2);
        }

        /// <summary>Length of a polyline.</summary>
        /// <param name="Points">Centreline.</param>
        /// <returns>Metres.</returns>
        private static Double PolylineLength
            (
            IReadOnlyList<(Double X, Double Y)>? Points
            )
        {
            if ((Points == null) || (Points.Count < 2))
            {
                return 0.0;
            }

            Double Total = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Total += Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }

            return Total;
        }

        /// <summary>Heading at the end of a polyline.</summary>
        /// <param name="Points">Centreline.</param>
        /// <param name="Heading">Radians anticlockwise from east.</param>
        /// <param name="Length">Length of the last piece.</param>
        /// <returns>False when no piece has a length.</returns>
        private static Boolean EndHeading
            (
            List<(Double X, Double Y)> Points,
            out Double Heading,
            out Double Length
            )
        {
            Heading = 0.0;
            Length = 0.0;
            for (Int32 Index = Points.Count - 1; Index > 0; Index -= 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length > 1e-6)
                {
                    Heading = Math.Atan2(Dy, Dx);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Heading at the start of a polyline.</summary>
        /// <param name="Points">Centreline.</param>
        /// <param name="Heading">Radians anticlockwise from east.</param>
        /// <returns>False when no piece has a length.</returns>
        private static Boolean StartHeading
            (
            List<(Double X, Double Y)> Points,
            out Double Heading
            )
        {
            Heading = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                if (((Dx * Dx) + (Dy * Dy)) > 1e-12)
                {
                    Heading = Math.Atan2(Dy, Dx);
                    return true;
                }
            }

            return false;
        }

        /// <summary>Departure pose of a segment.</summary>
        /// <param name="Segment">Anchor.</param>
        /// <param name="Pose">End point and departure heading.</param>
        /// <returns>False when the segment has no heading.</returns>
        private static Boolean PoseAtEnd
            (
            LifecyclePlanner.Segment Segment,
            out DubinsConnector.Pose Pose
            )
        {
            Pose = new DubinsConnector.Pose(0.0, 0.0, 0.0);
            if ((Segment.Points == null) || !EndHeading(Segment.Points, out Double Heading, out _))
            {
                return false;
            }

            (Double X, Double Y) End = Segment.Points[Segment.Points.Count - 1];
            Pose = new DubinsConnector.Pose(End.X, End.Y, Heading);
            return true;
        }

        /// <summary>
        /// Uses a neighbouring piece's heading when this anchor is only a point.
        /// The point stays on the stub. The heading comes from the nearest segment that has one.
        /// </summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <param name="Index">Stub segment.</param>
        /// <param name="AtEnd">True borrows a departure heading. False borrows an arrival heading.</param>
        /// <param name="Pose">Point on the stub, heading from the neighbour.</param>
        /// <returns>False when no neighbour has a heading.</returns>
        private static Boolean BorrowHeading
            (
            List<LifecyclePlanner.Segment> Segments,
            Int32 Index,
            Boolean AtEnd,
            out DubinsConnector.Pose Pose
            )
        {
            Pose = new DubinsConnector.Pose(0.0, 0.0, 0.0);
            if ((Index < 0) || (Index >= Segments.Count))
            {
                return false;
            }

            List<(Double X, Double Y)>? Stub = Segments[Index].Points;
            if ((Stub == null) || (Stub.Count == 0))
            {
                return false;
            }

            (Double X, Double Y) At = AtEnd ? Stub[Stub.Count - 1] : Stub[0];
            if (AtEnd)
            {
                for (Int32 Look = Index; Look >= 0; Look -= 1)
                {
                    List<(Double X, Double Y)>? Points = Segments[Look].Points;
                    if ((Points != null) && EndHeading(Points, out Double Heading, out _))
                    {
                        Pose = new DubinsConnector.Pose(At.X, At.Y, Heading);
                        return true;
                    }
                }
            }
            else
            {
                for (Int32 Look = Index; Look < Segments.Count; Look += 1)
                {
                    List<(Double X, Double Y)>? Points = Segments[Look].Points;
                    if ((Points != null) && StartHeading(Points, out Double Heading))
                    {
                        Pose = new DubinsConnector.Pose(At.X, At.Y, Heading);
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>Arrival pose of a segment.</summary>
        /// <param name="Segment">Anchor.</param>
        /// <param name="Pose">Start point and arrival heading.</param>
        /// <returns>False when the segment has no heading.</returns>
        private static Boolean PoseAtStart
            (
            LifecyclePlanner.Segment Segment,
            out DubinsConnector.Pose Pose
            )
        {
            Pose = new DubinsConnector.Pose(0.0, 0.0, 0.0);
            if ((Segment.Points == null) || !StartHeading(Segment.Points, out Double Heading))
            {
                return false;
            }

            Pose = new DubinsConnector.Pose(Segment.Points[0].X, Segment.Points[0].Y, Heading);
            return true;
        }

        /// <summary>Compass degrees from a math heading.</summary>
        /// <param name="Radians">Radians anticlockwise from east.</param>
        /// <returns>Degrees clockwise from north, in [0, 360).</returns>
        private static Double Compass
            (
            Double Radians
            )
        {
            Double Degrees = 90.0 - (Radians * 180.0 / Math.PI);
            Degrees %= 360.0;
            if (Degrees < 0.0)
            {
                Degrees += 360.0;
            }

            return Degrees;
        }

        /// <summary>Wraps a heading difference into (−π, π].</summary>
        /// <param name="Radians">Difference.</param>
        /// <returns>The wrapped difference.</returns>
        private static Double Wrap
            (
            Double Radians
            )
        {
            Double Turn = Radians;
            while (Turn <= -Math.PI)
            {
                Turn += Math.PI * 2.0;
            }

            while (Turn > Math.PI)
            {
                Turn -= Math.PI * 2.0;
            }

            return Turn;
        }

        /// <summary>True when two points are the same published location.</summary>
        /// <param name="A">First.</param>
        /// <param name="B">Second.</param>
        /// <returns>False when they differ by more than 2 cm.</returns>
        private static Boolean Near
            (
            (Double X, Double Y) A,
            (Double X, Double Y) B
            )
        {
            Double Dx = A.X - B.X;
            Double Dy = A.Y - B.Y;
            return ((Dx * Dx) + (Dy * Dy)) <= (0.02 * 0.02);
        }

        /// <summary>True for cut, fill, or grade.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>False for a blade-up segment.</returns>
        private static Boolean IsBladeDown
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return (Phase == LifecyclePlanner.Phase.Cut)
                || (Phase == LifecyclePlanner.Phase.Fill)
                || (Phase == LifecyclePlanner.Phase.Grade);
        }

        /// <summary>True for a blade-up connector the hard wall may replace.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>False for a lineup, an exit, or blade-down work.</returns>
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

        /// <summary>True when the previous segment is the lineup for this work.</summary>
        /// <param name="Work">Blade-down phase.</param>
        /// <param name="Other">Previous phase.</param>
        /// <returns>False for a different lineup.</returns>
        private static Boolean IsLineupFor
            (
            LifecyclePlanner.Phase Work,
            LifecyclePlanner.Phase Other
            )
        {
            if (Work == LifecyclePlanner.Phase.Cut)
            {
                return Other == LifecyclePlanner.Phase.LineupCut;
            }

            if (Work == LifecyclePlanner.Phase.Fill)
            {
                return Other == LifecyclePlanner.Phase.LineupFill;
            }

            return (Work == LifecyclePlanner.Phase.Grade)
                && (Other == LifecyclePlanner.Phase.LineupGrade);
        }

        /// <summary>True when the next segment is the exit for this work.</summary>
        /// <param name="Work">Blade-down phase.</param>
        /// <param name="Other">Next phase.</param>
        /// <returns>False for a different exit.</returns>
        private static Boolean IsExitFor
            (
            LifecyclePlanner.Phase Work,
            LifecyclePlanner.Phase Other
            )
        {
            if (Work == LifecyclePlanner.Phase.Cut)
            {
                return Other == LifecyclePlanner.Phase.ExitCut;
            }

            if (Work == LifecyclePlanner.Phase.Fill)
            {
                return Other == LifecyclePlanner.Phase.ExitFill;
            }

            return (Work == LifecyclePlanner.Phase.Grade)
                && (Other == LifecyclePlanner.Phase.ExitGrade);
        }

        /// <summary>
        /// Cells and warnings from one hard-wall pass.
        /// Volumes stay zero until <see cref="SumPlannedVolumes"/> reads the haul list.
        /// </summary>
        internal sealed class Report
        {
            /// <summary>Initializes an empty report.</summary>
            /// <param name="HalfWidthM">Half the blade width, in metres.</param>
            internal Report
                (
                Double HalfWidthM
                )
            {
                this.HalfWidthM = HalfWidthM;
                OffsetCells = new HashSet<(Int32 Bx, Int32 By)>();
                CurvedCells = new HashSet<(Int32 Bx, Int32 By)>();
                ClippedCells = new HashSet<(Int32 Bx, Int32 By)>();
                WithheldCells = new HashSet<(Int32 Bx, Int32 By)>();
                Issues = new List<DrivabilityIssue>();
            }

            /// <summary>Gets half the blade width, in metres.</summary>
            internal Double HalfWidthM { get; }

            /// <summary>Gets cells a parallel inset no longer covers.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> OffsetCells { get; }

            /// <summary>Gets cells a curved lane end no longer covers.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> CurvedCells { get; }

            /// <summary>Gets cells dropped because the piece could not stay inside.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> ClippedCells { get; }

            /// <summary>Gets every cell the end surface should leave unapplied.</summary>
            internal HashSet<(Int32 Bx, Int32 By)> WithheldCells { get; }

            /// <summary>Gets warnings for joins that could not be drawn inside.</summary>
            internal List<DrivabilityIssue> Issues { get; }

            /// <summary>Gets how many manual-assist segments this pass added.</summary>
            internal Int32 ManualAssistsAdded { get; set; }

            /// <summary>Gets how many joins were not drawn.</summary>
            internal Int32 Warnings { get; set; }

            /// <summary>Gets planned offset cells after <see cref="SumPlannedVolumes"/>.</summary>
            internal Int32 OffsetPlannedCells { get; private set; }

            /// <summary>Gets planned volume the parallel inset leaves, in bank cubic yards.</summary>
            internal Double OffsetBcy { get; private set; }

            /// <summary>Gets how many of <see cref="OffsetPlannedCells"/> sit on the mask edge.</summary>
            internal Int32 OffsetEdgeCells { get; private set; }

            /// <summary>Gets planned cells the curved ends leave.</summary>
            internal Int32 CurvedPlannedCells { get; private set; }

            /// <summary>Gets planned volume the curved ends leave, in bank cubic yards.</summary>
            internal Double CurvedBcy { get; private set; }

            /// <summary>Gets planned cells a trim leaves.</summary>
            internal Int32 ClippedPlannedCells { get; private set; }

            /// <summary>Gets planned volume a trim leaves, in bank cubic yards.</summary>
            internal Double ClippedBcy { get; private set; }

            /// <summary>Rebuilds <see cref="WithheldCells"/> from the three sets.</summary>
            internal void RebuildWithheld
                (
                )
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

                foreach ((Int32 Bx, Int32 By) Cell in ClippedCells)
                {
                    WithheldCells.Add(Cell);
                }
            }

            /// <summary>
            /// Sums haul depth on the uncovered cells.
            /// A cell the haul does not list adds nothing: it was not planned work.
            /// </summary>
            /// <param name="Passes">Published hauls. Null leaves the volumes at zero.</param>
            /// <param name="Grid">Cell area and the edge test.</param>
            internal void SumPlannedVolumes
                (
                IReadOnlyList<Pass>? Passes,
                Grid Grid
                )
            {
                OffsetPlannedCells = 0;
                OffsetBcy = 0.0;
                OffsetEdgeCells = 0;
                CurvedPlannedCells = 0;
                CurvedBcy = 0.0;
                ClippedPlannedCells = 0;
                ClippedBcy = 0.0;
                if ((Passes == null) || (Grid == null))
                {
                    return;
                }

                Dictionary<(Int32 Bx, Int32 By), Double> Depth = new Dictionary<(Int32 Bx, Int32 By), Double>();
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

                Double Factor = Grid.AreaM2 * Constants.M3_TO_CY;
                Boolean[,] Edge = EdgeCells(Grid);
                SumSet(OffsetCells, Depth, Factor, Edge, out Int32 OffsetCount, out Double OffsetVolume, out Int32 EdgeCount);
                OffsetPlannedCells = OffsetCount;
                OffsetBcy = OffsetVolume;
                OffsetEdgeCells = EdgeCount;
                SumSet(CurvedCells, Depth, Factor, Edge, out Int32 CurvedCount, out Double CurvedVolume, out _);
                CurvedPlannedCells = CurvedCount;
                CurvedBcy = CurvedVolume;
                SumSet(ClippedCells, Depth, Factor, Edge, out Int32 ClippedCount, out Double ClippedVolume, out _);
                ClippedPlannedCells = ClippedCount;
                ClippedBcy = ClippedVolume;
            }

            /// <summary>Unions another report. A null report adds nothing.</summary>
            /// <param name="Other">Cells and warnings to add.</param>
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

                foreach ((Int32 Bx, Int32 By) Cell in Other.ClippedCells)
                {
                    ClippedCells.Add(Cell);
                }

                RebuildWithheld();
                ManualAssistsAdded += Other.ManualAssistsAdded;
                Warnings += Other.Warnings;
                Issues.AddRange(Other.Issues);
            }

            /// <summary>Text for <c>hardwall.txt</c>.</summary>
            /// <returns>The report, one fact per line.</returns>
            internal String Format
                (
                )
            {
                StringBuilder Text = new StringBuilder();
                Text.AppendLine("hard_wall=on");
                Text.AppendLine("half_width_m=" + HalfWidthM.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("offset_cells=" + OffsetPlannedCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("offset_edge_cells=" + OffsetEdgeCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("offset_bcy=" + OffsetBcy.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("offset_geometric_cells=" + OffsetCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("curved_cells=" + CurvedPlannedCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("curved_bcy=" + CurvedBcy.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("curved_geometric_cells=" + CurvedCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("clipped_cells=" + ClippedPlannedCells.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("clipped_bcy=" + ClippedBcy.ToString("0.######", CultureInfo.InvariantCulture));
                Text.AppendLine("clipped_geometric_cells=" + ClippedCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("withheld_cells=" + WithheldCells.Count.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("manual_assists_added=" + ManualAssistsAdded.ToString(CultureInfo.InvariantCulture));
                Text.AppendLine("warnings=" + Warnings.ToString(CultureInfo.InvariantCulture));
                for (Int32 Index = 0; Index < Issues.Count; Index += 1)
                {
                    Text.AppendLine(Issues[Index].Warning);
                }

                return Text.ToString();
            }

            /// <summary>Adds cell depths. A repeated cell keeps both applications.</summary>
            /// <param name="Depth">Running depth by cell.</param>
            /// <param name="Cells">Haul cells. Null adds nothing.</param>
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
                    ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                    if (Depth.TryGetValue(Entry.Cell, out Double Have))
                    {
                        Depth[Entry.Cell] = Have + Entry.DepthM;
                    }
                    else
                    {
                        Depth[Entry.Cell] = Entry.DepthM;
                    }
                }
            }

            /// <summary>Sums one uncovered set against the haul depths.</summary>
            /// <param name="Cells">Uncovered cells.</param>
            /// <param name="Depth">Planned depth by cell.</param>
            /// <param name="Factor">Bank cubic yards per metre of depth.</param>
            /// <param name="Edge">Edge-cell mask.</param>
            /// <param name="Count">Planned cells in the set.</param>
            /// <param name="Volume">Planned bank cubic yards.</param>
            /// <param name="EdgeCount">How many of those cells are on the mask edge.</param>
            private static void SumSet
                (
                HashSet<(Int32 Bx, Int32 By)> Cells,
                Dictionary<(Int32 Bx, Int32 By), Double> Depth,
                Double Factor,
                Boolean[,] Edge,
                out Int32 Count,
                out Double Volume,
                out Int32 EdgeCount
                )
            {
                Count = 0;
                Volume = 0.0;
                EdgeCount = 0;
                foreach ((Int32 Bx, Int32 By) Cell in Cells)
                {
                    if (!Depth.TryGetValue(Cell, out Double Metres))
                    {
                        continue;
                    }

                    Count += 1;
                    Volume += Metres * Factor;
                    if ((Cell.By >= 0) && (Cell.By < Edge.GetLength(0))
                        && (Cell.Bx >= 0) && (Cell.Bx < Edge.GetLength(1))
                        && Edge[Cell.By, Cell.Bx])
                    {
                        EdgeCount += 1;
                    }
                }
            }

            /// <summary>True for a valid cell with a missing orthogonal neighbour.</summary>
            /// <param name="Field">Valid-cell mask.</param>
            /// <returns>The edge mask.</returns>
            private static Boolean[,] EdgeCells
                (
                Grid Field
                )
            {
                Boolean[,] Edge = new Boolean[Field.Height, Field.Width];
                Int32[] Dx = { 1, -1, 0, 0 };
                Int32[] Dy = { 0, 0, 1, -1 };
                for (Int32 By = 0; By < Field.Height; By += 1)
                {
                    for (Int32 Bx = 0; Bx < Field.Width; Bx += 1)
                    {
                        if (!Field.Valid[By, Bx])
                        {
                            continue;
                        }

                        for (Int32 Side = 0; Side < 4; Side += 1)
                        {
                            Int32 Nx = Bx + Dx[Side];
                            Int32 Ny = By + Dy[Side];
                            if ((Nx < 0) || (Ny < 0) || (Nx >= Field.Width) || (Ny >= Field.Height) || !Field.Valid[Ny, Nx])
                            {
                                Edge[By, Bx] = true;
                                break;
                            }
                        }
                    }
                }

                return Edge;
            }
        }
    }
}

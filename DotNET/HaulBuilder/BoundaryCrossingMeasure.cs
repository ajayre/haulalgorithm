using System.Globalization;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Measures published guidance that leaves the field mask.
    /// The haul list, the lifecycle points, and the hours already stored on the
    /// result are not changed. Alternatives are built on copies.
    /// </summary>
    internal static class BoundaryCrossingMeasure
    {
        /// <summary>Along-track step used to split a centreline into inside and outside pieces.</summary>
        private const Double SAMPLE_M = 0.1;

        /// <summary>
        /// Writes <c>boundary.txt</c> for one finished run.
        /// The mask is <see cref="Grid.ContainsWorldXy"/>, the same test the
        /// leave-field checks use. It is the valid-cell mask, not an AGD ring.
        /// </summary>
        /// <param name="Result">Finished run. A missing lifecycle writes an explanation.</param>
        /// <param name="OutDir">Directory that already holds the summary.</param>
        internal static void Write
            (
            HaulBuilderResult Result,
            String OutDir
            )
        {
            StringBuilder Text = new StringBuilder();
            Text.AppendLine("boundary=valid-cell mask (Grid.ContainsWorldXy and Grid.MetresOutside)");
            if ((Result == null) || (Result.Grid == null) || (Result.LifecycleGuidance == null))
            {
                Text.AppendLine("No published lifecycle.");
                File.WriteAllText(Path.Combine(OutDir, "boundary.txt"), Text.ToString(), new UTF8Encoding(false));
                return;
            }

            Double HalfFt = HalfWidthFt(Result.Options);
            Double HalfM = HalfFt * Constants.FEET_TO_METERS;
            Text.AppendLine("equipment_width_ft=" + (HalfFt * 2.0).ToString("0.###", CultureInfo.InvariantCulture));
            Text.AppendLine("half_width_ft=" + HalfFt.ToString("0.###", CultureInfo.InvariantCulture));
            Text.AppendLine("half_width_m=" + HalfM.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine("sample_m=" + SAMPLE_M.ToString("0.0", CultureInfo.InvariantCulture));
            if (Result.LeaveField != null)
            {
                Text.AppendLine("published_leaving_line=" + Result.LeaveField.Format());
            }

            GeometryReport Geometry = MeasureGeometry(
                Result.Grid,
                Result.LifecycleGuidance.Segments,
                HalfM);
            AppendGeometry(Text, Geometry);
            ContinuityReport Continuity = MeasureContinuity(Result.LifecycleGuidance.Segments);
            AppendContinuity(Text, Continuity);
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Continuity: gaps {0}, heading jumps {1}.",
                Continuity.Gaps,
                Continuity.HeadingJumps));
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Boundary geometry: centreline stretches {0}, footprint stretches {1}.",
                Geometry.CenterlineStretches,
                Geometry.FootprintStretches));

            AvoidanceReport Avoidance = MeasureAvoidance(
                Result.Grid,
                Result.LifecycleGuidance.Segments,
                Result.Options,
                Geometry.BladeUpCenterlineSegments);
            AppendAvoidance(Text, Result, Avoidance);
            File.WriteAllText(Path.Combine(OutDir, "boundary.txt"), Text.ToString(), new UTF8Encoding(false));
            Console.WriteLine("Wrote " + Path.Combine(OutDir, "boundary.txt"));
        }

        /// <summary>
        /// Half the equipment width, in feet. The brief's 7 ft is half of the 14 ft default.
        /// A missing option uses that default.
        /// </summary>
        /// <param name="Options">Run options, or null.</param>
        /// <returns>Half-width in feet.</returns>
        private static Double HalfWidthFt
            (
            HaulBuilderOptions? Options
            )
        {
            Double WidthFt = (Options != null) && (Options.EquipmentWidthFt > 0.0)
                ? Options.EquipmentWidthFt
                : 14.0;
            return WidthFt * Constants.HALF_SCALE;
        }

        /// <summary>
        /// Measures centreline and footprint stretches, and the blade-down edge-cell volume.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Segments">Published lifecycle in drive order.</param>
        /// <param name="HalfWidthM">Half the equipment width, in metres.</param>
        /// <returns>The aggregated counts. Never null.</returns>
        internal static GeometryReport MeasureGeometry
            (
            Grid Field,
            IReadOnlyList<LifecyclePlanner.Segment> Segments,
            Double HalfWidthM
            )
        {
            GeometryReport Report = new GeometryReport();
            if ((Field == null) || (Segments == null))
            {
                return Report;
            }

            Boolean[,] Edge = EdgeCells(Field);
            Double[,] Supply = Field.SupplyGrid();
            Double[,] Demand = Field.DemandGrid();
            HashSet<(Int32 Bx, Int32 By)> Counted = new HashSet<(Int32 Bx, Int32 By)>();
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Segments[Index];
                if ((Segment == null) || (Segment.Points == null) || (Segment.Points.Count == 0))
                {
                    continue;
                }

                WalkSegment(
                    Field,
                    Edge,
                    Supply,
                    Demand,
                    Segment,
                    Index,
                    HalfWidthM,
                    Report,
                    Counted);
            }

            Report.CenterlinePhases.Sort(PhaseOrder);
            Report.FootprintPhases.Sort(PhaseOrder);
            return Report;
        }

        /// <summary>
        /// True for a valid cell that shares a side with a missing or invalid cell.
        /// Corner-only contact is not an edge. A centreline has to cross a side to leave the mask.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <returns>A mask the same shape as the grid.</returns>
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
                        if ((Nx < 0) || (Ny < 0) || (Nx >= Field.Width) || (Ny >= Field.Height)
                            || !Field.Valid[Ny, Nx])
                        {
                            Edge[By, Bx] = true;
                            break;
                        }
                    }
                }
            }

            return Edge;
        }

        /// <summary>
        /// Splits one segment into outside stretches and, for blade-down work, sums edge-cell volume.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Edge">Edge-cell mask.</param>
        /// <param name="Supply">Design cut, bank cubic yards.</param>
        /// <param name="Demand">Design fill, bank cubic yards.</param>
        /// <param name="Segment">Published segment.</param>
        /// <param name="Index">Index in the published list.</param>
        /// <param name="HalfWidthM">Half the equipment width, in metres.</param>
        /// <param name="Report">Totals being filled.</param>
        /// <param name="Counted">Edge cells already added to the field volume, so a cell is not billed twice.</param>
        private static void WalkSegment
            (
            Grid Field,
            Boolean[,] Edge,
            Double[,] Supply,
            Double[,] Demand,
            LifecyclePlanner.Segment Segment,
            Int32 Index,
            Double HalfWidthM,
            GeometryReport Report,
            HashSet<(Int32 Bx, Int32 By)> Counted
            )
        {
            String Origin = OriginOf(Segment);
            Stretch Center = new Stretch();
            Stretch Foot = new Stretch();
            Boolean CenterOut = false;
            Boolean FootOut = false;
            HashSet<(Int32 Bx, Int32 By)> Hit = new HashSet<(Int32 Bx, Int32 By)>();
            List<(Double X, Double Y)> Points = Segment.Points;
            if (Points.Count == 1)
            {
                // A pose with no length can still sit outside. It counts as a stretch of zero length.
                        ConsiderPiece(
                            Field, Edge, HalfWidthM, Points[0], Points[0], Points[0], 0.0,
                            Segment, Origin, Report, Center, Foot, ref CenterOut, ref FootOut, Hit);
            }
            else
            {
                for (Int32 Vertex = 1; Vertex < Points.Count; Vertex += 1)
                {
                    (Double X, Double Y) From = Points[Vertex - 1];
                    (Double X, Double Y) To = Points[Vertex];
                    Double Dx = To.X - From.X;
                    Double Dy = To.Y - From.Y;
                    Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                    Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Length / SAMPLE_M));
                    Double Step = Length / Steps;
                    for (Int32 StepIndex = 0; StepIndex < Steps; StepIndex += 1)
                    {
                        Double T0 = (Double)StepIndex / Steps;
                        Double T1 = (Double)(StepIndex + 1) / Steps;
                        Double Tm = (T0 + T1) * Constants.HALF_SCALE;
                        ConsiderPiece(
                            Field,
                            Edge,
                            HalfWidthM,
                            Lerp(From, To, T0),
                            Lerp(From, To, Tm),
                            Lerp(From, To, T1),
                            Step,
                            Segment,
                            Origin,
                            Report,
                            Center,
                            Foot,
                            ref CenterOut,
                            ref FootOut,
                            Hit);
                    }
                }
            }

            CloseStretch(Center, Segment, Origin, true, Report);
            CloseStretch(Foot, Segment, Origin, false, Report);
            if (CenterOut && IsBladeUp(Segment.Phase))
            {
                Report.BladeUpCenterlineSegments.Add(Index);
            }

            if (!IsBladeDownWork(Segment.Phase) || (!CenterOut && !FootOut))
            {
                return;
            }

            // The run is counted once. Its edge cells are billed once for the field.
            if (CenterOut)
            {
                Report.BladeDownRunsCenterline += 1;
            }
            else
            {
                Report.BladeDownRunsFootprintOnly += 1;
            }

            foreach ((Int32 Bx, Int32 By) Cell in Hit)
            {
                if (!Edge[Cell.By, Cell.Bx] || !Counted.Add(Cell))
                {
                    continue;
                }

                Report.EdgeCells += 1;
                Double Volume = VolumeBcy(Segment.Phase, Supply, Demand, Cell.Bx, Cell.By);
                if (Segment.Phase == LifecyclePlanner.Phase.Cut)
                {
                    Report.EdgeCutBcy += Volume;
                }
                else if (Segment.Phase == LifecyclePlanner.Phase.Fill)
                {
                    Report.EdgeFillBcy += Volume;
                }
                else
                {
                    Report.EdgeGradeBcy += Volume;
                }
            }
        }

        /// <summary>
        /// Classifies one short piece and folds it into the open stretches.
        /// A piece with one end outside contributes half its length, matching the
        /// connector total already printed for a straddling sample, at this step.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Edge">Edge-cell mask.</param>
        /// <param name="HalfWidthM">Half the equipment width, in metres.</param>
        /// <param name="Start">Piece start.</param>
        /// <param name="Mid">Piece midpoint.</param>
        /// <param name="End">Piece end.</param>
            /// <param name="Length">Piece length in metres.</param>
            /// <param name="Segment">Segment that owns the piece.</param>
            /// <param name="Origin">Code path that wrote the segment.</param>
            /// <param name="Report">Totals a finished stretch is added to.</param>
            /// <param name="Center">Open centreline stretch.</param>
            /// <param name="Foot">Open footprint stretch.</param>
        /// <param name="CenterOut">Set when this segment's centreline leaves the mask.</param>
        /// <param name="FootOut">Set when this segment's footprint leaves the mask.</param>
        /// <param name="Hit">Valid cells touched by the centreline or an inside offset.</param>
        private static void ConsiderPiece
            (
            Grid Field,
            Boolean[,] Edge,
            Double HalfWidthM,
            (Double X, Double Y) Start,
            (Double X, Double Y) Mid,
            (Double X, Double Y) End,
            Double Length,
            LifecyclePlanner.Segment Segment,
            String Origin,
            GeometryReport Report,
            Stretch Center,
            Stretch Foot,
            ref Boolean CenterOut,
            ref Boolean FootOut,
            HashSet<(Int32 Bx, Int32 By)> Hit
            )
        {
            Probe StartProbe = ProbePoint(Field, Start, End, HalfWidthM);
            Probe MidProbe = ProbePoint(Field, Mid, End, HalfWidthM);
            Probe EndProbe = ProbePoint(Field, End, Start, HalfWidthM);
            NoteCell(Field, Start, Hit);
            NoteCell(Field, Mid, Hit);
            NoteCell(Field, End, Hit);
            NoteCell(Field, StartProbe.Left, Hit);
            NoteCell(Field, StartProbe.Right, Hit);
            NoteCell(Field, MidProbe.Left, Hit);
            NoteCell(Field, MidProbe.Right, Hit);
            NoteCell(Field, EndProbe.Left, Hit);
            NoteCell(Field, EndProbe.Right, Hit);

            Int32 CenterEnds = (StartProbe.CenterOut ? 1 : 0) + (EndProbe.CenterOut ? 1 : 0);
            Boolean CenterPiece = (CenterEnds > 0) || MidProbe.CenterOut;
            if (CenterPiece)
            {
                CenterOut = true;
                Double Share = CenterEnds == 1 ? Length * Constants.HALF_SCALE : Length;
                Double Dist = Math.Max(StartProbe.CenterDist, Math.Max(MidProbe.CenterDist, EndProbe.CenterDist));
                String Side = FarthestSide(StartProbe, MidProbe, EndProbe, false);
                Center.Add(Share, Dist, Side);
            }
            else if (Center.Open)
            {
                // The run went back inside. The next outside piece is a new stretch.
                CloseStretch(Center, Segment, Origin, true, Report);
            }

            Int32 FootEnds = (StartProbe.FootOut ? 1 : 0) + (EndProbe.FootOut ? 1 : 0);
            Boolean FootPiece = (FootEnds > 0) || MidProbe.FootOut;
            if (FootPiece)
            {
                FootOut = true;
                Double Share = FootEnds == 1 ? Length * Constants.HALF_SCALE : Length;
                Double Dist = Math.Max(StartProbe.FootDist, Math.Max(MidProbe.FootDist, EndProbe.FootDist));
                String Side = FarthestSide(StartProbe, MidProbe, EndProbe, true);
                Foot.Add(Share, Dist, Side);
            }
            else if (Foot.Open)
            {
                CloseStretch(Foot, Segment, Origin, false, Report);
            }
        }

        /// <summary>
        /// Records a valid cell the sample landed in.
        /// A sample outside the mask has no cell.
        /// </summary>
            /// <param name="Field">Valid-cell mask.</param>
            /// <param name="Point">World point.</param>
            /// <param name="Hit">Cells touched by this run.</param>
            private static void NoteCell
                (
                Grid Field,
                (Double X, Double Y) Point,
                HashSet<(Int32 Bx, Int32 By)> Hit
                )
            {
                if (!Field.ContainsWorldXy(Point.X, Point.Y))
                {
                    return;
                }

                Int32 Bx = (Int32)Math.Floor((Point.X - Field.MinX) / Field.GridSizeM);
                Int32 By = (Int32)Math.Floor((Point.Y - Field.MinY) / Field.GridSizeM);
                if ((Bx < 0) || (By < 0) || (Bx >= Field.Width) || (By >= Field.Height) || !Field.Valid[By, Bx])
                {
                    return;
                }

                // The edge test happens when the volume is summed. Here every entered cell is kept.
                Hit.Add((Bx, By));
            }

        /// <summary>
        /// Samples the centreline and the two offsets at one point.
        /// The offset direction is perpendicular to the piece. A zero-length piece has no offset.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="At">Point to sample.</param>
        /// <param name="Other">The other end of the piece, used only for the perpendicular.</param>
        /// <param name="HalfWidthM">Half the equipment width, in metres.</param>
        /// <returns>The inside/outside state of the centre and the footprint.</returns>
        private static Probe ProbePoint
            (
            Grid Field,
            (Double X, Double Y) At,
            (Double X, Double Y) Other,
            Double HalfWidthM
            )
        {
            Probe Result = new Probe();
            Result.CenterSide = String.Empty;
            Result.FootSide = String.Empty;
            Result.CenterOut = !Field.ContainsWorldXy(At.X, At.Y);
            Result.CenterDist = Result.CenterOut ? Field.MetresOutside(At.X, At.Y, out Result.CenterSide) : 0.0;
            Result.Left = At;
            Result.Right = At;
            Double Dx = Other.X - At.X;
            Double Dy = Other.Y - At.Y;
            Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
            if (!(Length > 1e-9) || !(HalfWidthM > 0.0))
            {
                Result.FootOut = Result.CenterOut;
                Result.FootDist = Result.CenterDist;
                Result.FootSide = Result.CenterSide;
                return Result;
            }

            Double Nx = -Dy / Length;
            Double Ny = Dx / Length;
            Result.Left = (At.X + (Nx * HalfWidthM), At.Y + (Ny * HalfWidthM));
            Result.Right = (At.X - (Nx * HalfWidthM), At.Y - (Ny * HalfWidthM));
            Boolean LeftOut = !Field.ContainsWorldXy(Result.Left.X, Result.Left.Y);
            Boolean RightOut = !Field.ContainsWorldXy(Result.Right.X, Result.Right.Y);
            Result.FootOut = Result.CenterOut || LeftOut || RightOut;
            Result.FootDist = Result.CenterDist;
            Result.FootSide = Result.CenterSide;
            if (LeftOut)
            {
                Double Dist = Field.MetresOutside(Result.Left.X, Result.Left.Y, out String Side);
                if (Dist > Result.FootDist)
                {
                    Result.FootDist = Dist;
                    Result.FootSide = Side;
                }
            }

            if (RightOut)
            {
                Double Dist = Field.MetresOutside(Result.Right.X, Result.Right.Y, out String Side);
                if (Dist > Result.FootDist)
                {
                    Result.FootDist = Dist;
                    Result.FootSide = Side;
                }
            }

            return Result;
        }

        /// <summary>Side of the farther of three probes, for the centreline or the footprint.</summary>
        /// <param name="Start">Piece start.</param>
        /// <param name="Mid">Piece midpoint.</param>
        /// <param name="End">Piece end.</param>
        /// <param name="Foot">True for the footprint distance.</param>
        /// <returns>North, east, south, west, or empty.</returns>
        private static String FarthestSide
            (
            Probe Start,
            Probe Mid,
            Probe End,
            Boolean Foot
            )
        {
            Double Best = -1.0;
            String Side = String.Empty;
            ConsiderSide(Foot ? Start.FootDist : Start.CenterDist, Foot ? Start.FootSide : Start.CenterSide, ref Best, ref Side);
            ConsiderSide(Foot ? Mid.FootDist : Mid.CenterDist, Foot ? Mid.FootSide : Mid.CenterSide, ref Best, ref Side);
            ConsiderSide(Foot ? End.FootDist : End.CenterDist, Foot ? End.FootSide : End.CenterSide, ref Best, ref Side);
            return Side;
        }

        /// <summary>Keeps the side of the larger distance.</summary>
        /// <param name="Distance">Metres outside.</param>
        /// <param name="Side">Side of that point.</param>
        /// <param name="Best">Largest distance so far.</param>
        /// <param name="BestSide">Side of that distance.</param>
        private static void ConsiderSide
            (
            Double Distance,
            String Side,
            ref Double Best,
            ref String BestSide
            )
        {
            if (Distance > Best)
            {
                Best = Distance;
                BestSide = Side ?? String.Empty;
            }
        }

        /// <summary>
        /// Commits an open stretch into the report.
        /// A stretch that never opened adds nothing.
        /// </summary>
        /// <param name="Stretch">Open stretch. Cleared when it was open.</param>
        /// <param name="Segment">Segment that owned the stretch.</param>
        /// <param name="Origin">Code path that wrote the segment.</param>
        /// <param name="Centerline">True for the centreline measure.</param>
        /// <param name="Report">Totals being filled.</param>
        private static void CloseStretch
            (
            Stretch Stretch,
            LifecyclePlanner.Segment Segment,
            String Origin,
            Boolean Centerline,
            GeometryReport Report
            )
        {
            // An inside piece already committed the previous stretch. Only a tail
            // that is still outside reaches here with Open set.
            if (!Stretch.Open)
            {
                return;
            }

            Int32[] Hist = Centerline ? Report.CenterlineHist : Report.FootprintHist;
            Hist[Bin(Stretch.MaxM)] += 1;
            PhaseRow Row = FindPhase(Centerline ? Report.CenterlinePhases : Report.FootprintPhases, Segment, Origin);
            Row.Stretches += 1;
            Row.OutsideM += Stretch.Metres;
            if (Stretch.MaxM > Row.MaxM)
            {
                Row.MaxM = Stretch.MaxM;
            }

            if (Centerline)
            {
                Report.CenterlineStretches += 1;
                Report.CenterlineMetres += Stretch.Metres;
                if (Stretch.MaxM > Report.CenterlineMaxMetres)
                {
                    Report.CenterlineMaxMetres = Stretch.MaxM;
                    Report.CenterlineMaxSide = Stretch.Side;
                }
            }
            else
            {
                Report.FootprintStretches += 1;
                Report.FootprintMetres += Stretch.Metres;
                if (Stretch.MaxM > Report.FootprintMaxMetres)
                {
                    Report.FootprintMaxMetres = Stretch.MaxM;
                    Report.FootprintMaxSide = Stretch.Side;
                }
            }

            Stretch.Reset();
        }

        /// <summary>
        /// Histogram bin for one stretch's farthest point.
        /// The breaks are 0.5, 2, 5, and 10 metres.
        /// </summary>
        /// <param name="Metres">Farthest distance of the stretch.</param>
        /// <returns>Bin index 0 through 4.</returns>
        private static Int32 Bin
            (
            Double Metres
            )
        {
            if (Metres < 0.5)
            {
                return 0;
            }

            if (Metres < 2.0)
            {
                return 1;
            }

            if (Metres < 5.0)
            {
                return 2;
            }

            if (Metres < 10.0)
            {
                return 3;
            }

            return 4;
        }

        /// <summary>Finds or creates the phase row for this segment.</summary>
        /// <param name="Rows">Rows for one measure.</param>
        /// <param name="Segment">Segment being closed.</param>
        /// <param name="Origin">Code path that wrote the segment.</param>
        /// <returns>The row to add this stretch to.</returns>
        private static PhaseRow FindPhase
            (
            List<PhaseRow> Rows,
            LifecyclePlanner.Segment Segment,
            String Origin
            )
        {
            for (Int32 Index = 0; Index < Rows.Count; Index += 1)
            {
                PhaseRow Row = Rows[Index];
                if ((Row.Phase == Segment.Phase) && (Row.Origin == Origin) && (Row.BladeDown == Segment.BladeDown))
                {
                    return Row;
                }
            }

            PhaseRow Created = new PhaseRow
            {
                Phase = Segment.Phase,
                Origin = Origin,
                BladeDown = Segment.BladeDown,
            };
            Rows.Add(Created);
            return Created;
        }

        /// <summary>
        /// Names the code path that wrote the published centreline.
        /// Join repair wins when it replaced the points. A two-point transit is the
        /// straight join the lifecycle draws after the transit planner fails.
        /// A longer straight transit is the corridor bridge or a sampled straight.
        /// </summary>
        /// <param name="Segment">Published segment.</param>
        /// <returns>A short origin label.</returns>
        internal static String OriginOf
            (
            LifecyclePlanner.Segment Segment
            )
        {
            if (LeaveFieldMeasure.WasJoinRepair(Segment))
            {
                return "join repair";
            }

            LifecyclePlanner.Phase Phase = Segment.Phase;
            if ((Phase == LifecyclePlanner.Phase.Cut)
                || (Phase == LifecyclePlanner.Phase.Fill)
                || (Phase == LifecyclePlanner.Phase.Grade))
            {
                return "coverage lane";
            }

            if ((Phase == LifecyclePlanner.Phase.LineupCut)
                || (Phase == LifecyclePlanner.Phase.LineupFill)
                || (Phase == LifecyclePlanner.Phase.LineupGrade))
            {
                return "lifecycle planner lineup";
            }

            if ((Phase == LifecyclePlanner.Phase.ExitCut)
                || (Phase == LifecyclePlanner.Phase.ExitFill)
                || (Phase == LifecyclePlanner.Phase.ExitGrade))
            {
                return "lifecycle planner exit straight";
            }

            if (Phase == LifecyclePlanner.Phase.ManualAssist)
            {
                return "transit planner manual assist";
            }

            if ((Phase == LifecyclePlanner.Phase.Transit)
                || (Phase == LifecyclePlanner.Phase.TransitToNextCut)
                || (Phase == LifecyclePlanner.Phase.TurnToGrade))
            {
                if ((Segment.Points != null) && (Segment.Points.Count <= 2))
                {
                    return "lifecycle planner straight join";
                }

                if (IsStraight(Segment.Points))
                {
                    return "lifecycle planner straight (corridor bridge or sampled join)";
                }

                return "lifecycle planner transit";
            }

            return "lifecycle planner";
        }

        /// <summary>True when every vertex lies on the chord, within 5 cm.</summary>
        /// <param name="Points">Centreline. Null is not straight.</param>
        /// <returns>True for a straight polyline.</returns>
        private static Boolean IsStraight
            (
            List<(Double X, Double Y)>? Points
            )
        {
            if ((Points == null) || (Points.Count < 3))
            {
                return Points != null;
            }

            (Double X, Double Y) From = Points[0];
            (Double X, Double Y) To = Points[Points.Count - 1];
            Double Dx = To.X - From.X;
            Double Dy = To.Y - From.Y;
            Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
            if (Length < 1e-6)
            {
                return true;
            }

            for (Int32 Index = 1; Index < Points.Count - 1; Index += 1)
            {
                Double Cross = ((Points[Index].X - From.X) * Dy) - ((Points[Index].Y - From.Y) * Dx);
                if (Math.Abs(Cross) / Length > 0.05)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>True for cut, fill, or grade.</summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>True when the blade is down in work.</returns>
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
        /// True for a blade-up leg the machine drives between work.
        /// Start and end poses are not crossings.
        /// </summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>True for lineup, exit, transit, turn, and manual assist.</returns>
        private static Boolean IsBladeUp
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return !IsBladeDownWork(Phase)
                && (Phase != LifecyclePlanner.Phase.Start)
                && (Phase != LifecyclePlanner.Phase.End);
        }

        /// <summary>
        /// Design volume of one cell for this work phase.
        /// Cut uses supply. Fill uses demand. Grade uses demand when the cell is a fill, otherwise supply.
        /// </summary>
        /// <param name="Phase">Cut, fill, or grade.</param>
        /// <param name="Supply">Design cut.</param>
        /// <param name="Demand">Design fill.</param>
        /// <param name="Bx">Cell column.</param>
        /// <param name="By">Cell row.</param>
        /// <returns>Bank cubic yards.</returns>
        private static Double VolumeBcy
            (
            LifecyclePlanner.Phase Phase,
            Double[,] Supply,
            Double[,] Demand,
            Int32 Bx,
            Int32 By
            )
        {
            if (Phase == LifecyclePlanner.Phase.Cut)
            {
                return Supply[By, Bx];
            }

            if (Phase == LifecyclePlanner.Phase.Fill)
            {
                return Demand[By, Bx];
            }

            Double Fill = Demand[By, Bx];
            return Fill > 0.0 ? Fill : Supply[By, Bx];
        }

        /// <summary>Linear point on a piece.</summary>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <param name="T">Fraction from 0 to 1.</param>
        /// <returns>The point.</returns>
        private static (Double X, Double Y) Lerp
            (
            (Double X, Double Y) From,
            (Double X, Double Y) To,
            Double T
            )
        {
            return (
                From.X + ((To.X - From.X) * T),
                From.Y + ((To.Y - From.Y) * T));
        }

        /// <summary>
        /// Tries an in-field replacement for every blade-up segment whose centreline leaves the mask.
        /// The published segments are not written. The clock is the existing guidance timing model,
        /// run on a copy with every avoidable leg replaced.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Options">Speeds and the turning diameter. Null skips the clock.</param>
        /// <param name="Indexes">Indexes of blade-up segments with centreline outside.</param>
        /// <returns>The avoidable count and the time delta.</returns>
        internal static AvoidanceReport MeasureAvoidance
            (
            Grid Field,
            IReadOnlyList<LifecyclePlanner.Segment> Segments,
            HaulBuilderOptions? Options,
            IReadOnlyList<Int32> Indexes
            )
        {
            AvoidanceReport Report = new AvoidanceReport();
            if ((Field == null) || (Segments == null) || (Indexes == null))
            {
                Report.TimingNote = "No lifecycle.";
                return Report;
            }

            Report.Crossings = Indexes.Count;
            Double RadiusM = TurningRadiusM(Options);
            Double SpacingM = Math.Min(Constants.HALF_SCALE, Field.GridSizeM);
            Dictionary<Int32, List<LifecyclePlanner.Segment>> Replacements =
                new Dictionary<Int32, List<LifecyclePlanner.Segment>>();
            (Int64 Calls, Int64 Successes, Int64 ExpansionLimitHits, Int64 Expansions, Int64 MaximumSuccessExpansions, Double ElapsedSeconds) Before =
                TransitPlanner.GetForwardDetourStatistics();
            IDisposable? Rules = (Options != null) ? SmallLoadRules.Push(Options) : null;
            try
            {
                using (LeaveField.Push(false))
                {
                    for (Int32 Place = 0; Place < Indexes.Count; Place += 1)
                    {
                        if ((Place > 0) && ((Place % 50) == 0))
                        {
                            Console.WriteLine(String.Format(
                                CultureInfo.InvariantCulture,
                                "Boundary avoidance {0}/{1}.",
                                Place,
                                Indexes.Count));
                        }

                        Int32 Index = Indexes[Place];
                        LifecyclePlanner.Segment Segment = Segments[Index];
                        if (!TryAlternative(Field, Segment, RadiusM, SpacingM, out List<LifecyclePlanner.Segment>? Parts, out String Reason, out String Builder))
                        {
                            Report.NotAvoidable += 1;
                            AddReason(Report, Reason);
                            continue;
                        }

                        Report.Avoidable += 1;
                        Replacements[Index] = Parts!;
                        if (Builder == "Dubins connector")
                        {
                            Report.WonByDubins += 1;
                        }
                        else if (Builder == "join repair")
                        {
                            Report.WonByJoin += 1;
                        }
                        else if (Builder == "transit manual assist")
                        {
                            Report.WonByTransitManual += 1;
                        }
                        else
                        {
                            Report.WonByTransitAuto += 1;
                        }
                    }
                }
            }
            finally
            {
                Rules?.Dispose();
            }

            (Int64 Calls, Int64 Successes, Int64 ExpansionLimitHits, Int64 Expansions, Int64 MaximumSuccessExpansions, Double ElapsedSeconds) After =
                TransitPlanner.GetForwardDetourStatistics();
            Report.ForwardDetourCalls = After.Calls - Before.Calls;
            TimeAlternatives(Segments, Options, Replacements, Report);
            return Report;
        }

        /// <summary>
        /// Builds the shortest in-field path the existing connectors can make between this leg's ends.
        /// An end that is already outside is not avoidable: those builders refuse an outside pose
        /// when leaving is forbidden, and moving the pose would move the haul.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Segment">Blade-up leg whose centreline leaves the mask.</param>
        /// <param name="RadiusM">Minimum turning radius.</param>
        /// <param name="SpacingM">Sample spacing the lifecycle used.</param>
        /// <param name="Parts">Replacement segments when one stays inside.</param>
        /// <param name="Reason">Why no in-field path was accepted.</param>
        /// <param name="Builder">Which builder produced the chosen path.</param>
        /// <returns>True when a path that stays in the mask was built.</returns>
        private static Boolean TryAlternative
            (
            Grid Field,
            LifecyclePlanner.Segment Segment,
            Double RadiusM,
            Double SpacingM,
            out List<LifecyclePlanner.Segment>? Parts,
            out String Reason,
            out String Builder
            )
        {
            Parts = null;
            Builder = String.Empty;
            Reason = String.Empty;
            List<(Double X, Double Y)> Points = Segment.Points;
            if ((Points == null) || (Points.Count < 2) || !DrivabilityCheck.IsLongEnough(Points))
            {
                Reason = "too short to read a heading (" + Segment.Phase + ")";
                return false;
            }

            (Double X, Double Y) Start = Points[0];
            (Double X, Double Y) End = Points[Points.Count - 1];
            Boolean StartIn = Field.ContainsWorldXy(Start.X, Start.Y);
            Boolean EndIn = Field.ContainsWorldXy(End.X, End.Y);
            if (!StartIn || !EndIn)
            {
                // The published pose is outside, so a connector that still meets it cannot stay inside.
                if (!StartIn && !EndIn)
                {
                    Reason = "both ends are outside the mask (" + Segment.Phase + ")";
                }
                else if (!StartIn)
                {
                    Reason = "leaves from outside the mask (" + Segment.Phase + ")";
                }
                else
                {
                    Reason = "arrives outside the mask (" + Segment.Phase + ")";
                }

                return false;
            }

            if (!(RadiusM > 0.0) || !(SpacingM > 0.0))
            {
                Reason = "no turning radius";
                return false;
            }

            Double StartHeading = DrivabilityCheck.ArrivalRadians(Points);
            Double EndHeading = DrivabilityCheck.DepartureRadians(Points);
            ConnectorPlanner.Pose StartPose = new ConnectorPlanner.Pose(Start.X, Start.Y, CompassDegrees(StartHeading));
            ConnectorPlanner.Pose EndPose = new ConnectorPlanner.Pose(End.X, End.Y, CompassDegrees(EndHeading));
            DubinsConnector.Pose StartDubins = new DubinsConnector.Pose(Start.X, Start.Y, StartHeading);
            DubinsConnector.Pose EndDubins = new DubinsConnector.Pose(End.X, End.Y, EndHeading);
            Choice? Best = null;
            ConnectorPlanner.Result Dubins = ConnectorPlanner.Connect(StartPose, EndPose, RadiusM, SpacingM, Field);
            if (Dubins.Success)
            {
                Consider(ref Best, "Dubins connector", Dubins.Points, Segment.Phase, false, Field);
            }
            else if (!String.IsNullOrEmpty(Dubins.FailureReason))
            {
                Reason = Dubins.FailureReason;
            }

            List<(Double X, Double Y)>? Joined = LifecycleJoinRepair.TryHardWall(StartDubins, EndDubins, RadiusM, Field);
            if (Joined != null)
            {
                Consider(ref Best, "join repair", Joined, Segment.Phase, false, Field);
            }

            // The forward search is the expensive one. Skip it when a shorter tool already stays inside.
            TransitPlanner.Result Transit = TransitPlanner.Connect(
                StartPose,
                EndPose,
                RadiusM,
                SpacingM,
                Field,
                AllowManualAssist: true,
                EdgeAllowanceM: Field.GridSizeM,
                AllowForwardDetour: false);
            if (!TookInside(ref Best, Transit, Segment, Field) && (Best == null))
            {
                Transit = TransitPlanner.Connect(
                    StartPose,
                    EndPose,
                    RadiusM,
                    SpacingM,
                    Field,
                    AllowManualAssist: true,
                    EdgeAllowanceM: Field.GridSizeM,
                    AllowForwardDetour: true);
                TookInside(ref Best, Transit, Segment, Field);
            }

            if (!Transit.Success && !String.IsNullOrEmpty(Transit.FailureReason))
            {
                Reason = Transit.FailureReason;
            }
            else if (Transit.Success && (Best == null))
            {
                // A forward detour can still sample outside. That is not the one-cell exterior curve.
                Reason = Transit.Mode.StartsWith("EXTERIOR", StringComparison.Ordinal)
                    ? "only an exterior curve fits (" + Transit.Mode + ")"
                    : "the search result still samples outside the mask (" + Transit.Mode + ")";
            }

            if (Best == null)
            {
                if (String.IsNullOrEmpty(Reason))
                {
                    Reason = "no in-field Dubins word, join, or transit (" + Segment.Phase + ")";
                }

                return false;
            }

            // The one-polyline choices stay unsegmented until the source route number is known.
            Best.Materialize(Segment);
            Parts = Best.Parts;
            Builder = Best.Name;
            Reason = String.Empty;
            return (Parts != null) && (Parts.Count > 0);
        }

        /// <summary>
        /// Keeps a transit result when its centreline stays in the mask and it is shorter.
        /// An exterior curve is a success for the planner and a failure for this hard wall.
        /// </summary>
        /// <param name="Best">Shortest in-field choice so far.</param>
        /// <param name="Transit">Planner result.</param>
        /// <param name="Segment">Leg being replaced. Supplies the phase and the load.</param>
        /// <param name="Field">Valid-cell mask.</param>
        /// <returns>True when this result stayed inside.</returns>
        private static Boolean TookInside
            (
            ref Choice? Best,
            TransitPlanner.Result Transit,
            LifecyclePlanner.Segment Segment,
            Grid Field
            )
        {
            if ((Transit == null) || !Transit.Success || (Transit.Points == null) || !StaysInside(Field, Transit.Points))
            {
                return false;
            }

            if ((Transit.Legs != null) && (Transit.Legs.Count > 0))
            {
                List<(Double X, Double Y)> Flat = new List<(Double X, Double Y)>();
                List<LifecyclePlanner.Segment> Parts = new List<LifecyclePlanner.Segment>();
                foreach (TransitPlanner.Leg Leg in Transit.Legs)
                {
                    if ((Leg.Points == null) || (Leg.Points.Count < 2) || !StaysInside(Field, Leg.Points))
                    {
                        return false;
                    }

                    LifecyclePlanner.Phase Phase = Leg.OperatorAlignmentRequired
                        ? LifecyclePlanner.Phase.ManualAssist
                        : Segment.Phase;
                    Parts.Add(CopySegment(Segment, Phase, Leg.Points));
                    Flat.AddRange(Leg.Points);
                }

                String Name = Transit.OperatorAlignmentRequired ? "transit manual assist" : "transit " + Transit.Mode;
                ConsiderParts(ref Best, Name, Parts, Flat, Field);
                return true;
            }

            Consider(
                ref Best,
                Transit.OperatorAlignmentRequired ? "transit manual assist" : "transit " + Transit.Mode,
                Transit.Points,
                Transit.OperatorAlignmentRequired ? LifecyclePlanner.Phase.ManualAssist : Segment.Phase,
                Transit.OperatorAlignmentRequired,
                Field);
            return true;
        }

        /// <summary>Keeps a single polyline when it stays inside and is shorter than the current choice.</summary>
        /// <param name="Best">Shortest in-field choice so far.</param>
        /// <param name="Name">Builder name.</param>
        /// <param name="Points">Candidate centreline.</param>
        /// <param name="Phase">Phase the replacement keeps. Manual assist is its own phase.</param>
        /// <param name="Manual">True when the path is an operator alignment.</param>
        /// <param name="Field">Valid-cell mask.</param>
        private static void Consider
            (
            ref Choice? Best,
            String Name,
            List<(Double X, Double Y)> Points,
            LifecyclePlanner.Phase Phase,
            Boolean Manual,
            Grid Field
            )
        {
            if (!StaysInside(Field, Points))
            {
                return;
            }

            List<LifecyclePlanner.Segment> Parts = new List<LifecyclePlanner.Segment>();
            // The caller fills the segment identity in ConsiderParts via a temporary. Phase is applied here.
            Choice Candidate = new Choice(Name, Points, Phase, Manual);
            if ((Best == null) || (Candidate.LengthM + 1e-6 < Best.LengthM))
            {
                Best = Candidate;
            }
        }

        /// <summary>Keeps a multi-leg transit when the whole centreline is shorter.</summary>
        /// <param name="Best">Shortest in-field choice so far.</param>
        /// <param name="Name">Builder name.</param>
        /// <param name="Parts">One segment per leg.</param>
        /// <param name="Flat">Legs joined, for the length.</param>
        /// <param name="Field">Valid-cell mask. Unused when the legs were already checked.</param>
        private static void ConsiderParts
            (
            ref Choice? Best,
            String Name,
            List<LifecyclePlanner.Segment> Parts,
            List<(Double X, Double Y)> Flat,
            Grid Field
            )
        {
            if (!StaysInside(Field, Flat))
            {
                return;
            }

            Double Length = PolylineLength(Flat);
            if ((Best == null) || (Length + 1e-6 < Best.LengthM))
            {
                Best = new Choice(Name, Parts, Length);
            }
        }

        /// <summary>
        /// True when every sample on the polyline is in a valid cell.
        /// The check includes the vertices and a point every <see cref="SAMPLE_M"/>.
        /// </summary>
        /// <param name="Field">Valid-cell mask.</param>
        /// <param name="Points">Candidate centreline.</param>
        /// <returns>False when any sample is outside or the line is empty.</returns>
        private static Boolean StaysInside
            (
            Grid Field,
            List<(Double X, Double Y)>? Points
            )
        {
            if ((Points == null) || (Points.Count < 2))
            {
                return false;
            }

            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                if (!Field.ContainsWorldXy(Points[Index].X, Points[Index].Y))
                {
                    return false;
                }
            }

            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                (Double X, Double Y) From = Points[Index - 1];
                (Double X, Double Y) To = Points[Index];
                Double Dx = To.X - From.X;
                Double Dy = To.Y - From.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Length / SAMPLE_M));
                for (Int32 Step = 1; Step < Steps; Step += 1)
                {
                    Double T = (Double)Step / Steps;
                    if (!Field.ContainsWorldXy(
                        From.X + (Dx * T),
                        From.Y + (Dy * T)))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Times the published lifecycle and the same lifecycle with every avoidable leg replaced.
        /// Both clocks use one <see cref="GuidanceTiming.Options"/>, so the delta is the path change.
        /// Zero replacements cost nothing and do not rebuild the clock.
        /// </summary>
        /// <param name="Segments">Published lifecycle.</param>
        /// <param name="Options">Speeds. Null leaves the delta untimed.</param>
        /// <param name="Replacements">Replacement segments keyed by published index.</param>
        /// <param name="Report">Receives the hour delta.</param>
        private static void TimeAlternatives
            (
            IReadOnlyList<LifecyclePlanner.Segment> Segments,
            HaulBuilderOptions? Options,
            Dictionary<Int32, List<LifecyclePlanner.Segment>> Replacements,
            AvoidanceReport Report
            )
        {
            if (Replacements.Count == 0)
            {
                Report.Timed = true;
                Report.TimingNote = "No avoidable crossing. Added time is zero.";
                return;
            }

            if (Options == null)
            {
                Report.TimingNote = "No options, so the guidance clock was not run.";
                return;
            }

            try
            {
                List<LifecyclePlanner.Segment> Baseline = LifecycleJoinRepair.CloneSegments(new List<LifecyclePlanner.Segment>(Segments));
                List<LifecyclePlanner.Segment> Alternative = new List<LifecyclePlanner.Segment>(Baseline.Count + Replacements.Count);
                for (Int32 Index = 0; Index < Baseline.Count; Index += 1)
                {
                    if (Replacements.TryGetValue(Index, out List<LifecyclePlanner.Segment>? Parts))
                    {
                        Alternative.AddRange(Parts);
                    }
                    else
                    {
                        Alternative.Add(Baseline[Index]);
                    }
                }

                GuidanceTiming.Options Clock = new GuidanceTiming.Options(Options);
                GuidanceTiming.Result BaseTime = GuidanceTiming.Estimate(
                    new LifecyclePlanner.Result(true, Baseline, 0, 0.0, String.Empty),
                    Clock);
                GuidanceTiming.Result AltTime = GuidanceTiming.Estimate(
                    new LifecyclePlanner.Result(true, Alternative, 0, 0.0, String.Empty),
                    Clock);
                Report.BaseDetHours = (BaseTime.MotionSeconds + BaseTime.EventSeconds) / Constants.SECONDS_PER_HOUR;
                Report.AltDetHours = (AltTime.MotionSeconds + AltTime.EventSeconds) / Constants.SECONDS_PER_HOUR;
                Report.BaseSchedHours = BaseTime.TotalSeconds / Constants.SECONDS_PER_HOUR;
                Report.AltSchedHours = AltTime.TotalSeconds / Constants.SECONDS_PER_HOUR;
                Report.AddedDetHours = Report.AltDetHours - Report.BaseDetHours;
                Report.AddedSchedHours = Report.AltSchedHours - Report.BaseSchedHours;
                Report.Timed = true;
                Report.TimingNote = "GuidanceTiming on the published segments and on the same segments with each avoidable leg replaced. ManualAssistOverheadS stays at the published value, which is 0, so an assist costs its motion.";
            }
            catch (Exception Ex)
            {
                Report.Timed = false;
                Report.TimingNote = Ex.GetType().Name + ": " + Ex.Message;
            }
        }

        /// <summary>Copies identity onto a new centreline. The source points are not shared.</summary>
        /// <param name="Source">Published segment.</param>
        /// <param name="Phase">Phase the replacement keeps.</param>
        /// <param name="Points">New centreline. Copied.</param>
        /// <returns>The replacement segment.</returns>
        private static LifecyclePlanner.Segment CopySegment
            (
            LifecyclePlanner.Segment Source,
            LifecyclePlanner.Phase Phase,
            List<(Double X, Double Y)> Points
            )
        {
            LifecyclePlanner.Segment Copy = new LifecyclePlanner.Segment(
                Phase,
                false,
                new List<(Double X, Double Y)>(Points),
                Source.Loaded);
            Copy.RouteNumber = Source.RouteNumber;
            return Copy;
        }

        /// <summary>Turning radius the lifecycle used, in metres.</summary>
        /// <param name="Options">Run options. Null uses the library default diameter.</param>
        /// <returns>Radius in metres.</returns>
        private static Double TurningRadiusM
            (
            HaulBuilderOptions? Options
            )
        {
            Double DiameterFt = (Options != null) && (Options.MinimumTurningDiameterFt > 0.0)
                ? Options.MinimumTurningDiameterFt
                : Constants.DEFAULT_TURNING_CIRCLE_FT;
            return DiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
        }

        /// <summary>
        /// Compass degrees clockwise from north.
        /// The drivability headings are radians anticlockwise from east, which is
        /// the conversion the join repair uses.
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

        /// <summary>Polyline length.</summary>
        /// <param name="Points">Points in order.</param>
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

        /// <summary>Groups a refusal under a stable label so the degree numbers do not each become a row.</summary>
        /// <param name="Report">Avoidance totals.</param>
        /// <param name="Reason">Builder text.</param>
        private static void AddReason
            (
            AvoidanceReport Report,
            String Reason
            )
        {
            String Key = Reason ?? String.Empty;
            if (Key.Contains("exceeds the", StringComparison.Ordinal))
            {
                Key = "heading correction exceeds the 30 deg operator limit";
            }

            if (!Report.Reasons.TryGetValue(Key, out Int32 Count))
            {
                Count = 0;
            }

            Report.Reasons[Key] = Count + 1;
        }

        /// <summary>Sorts phase rows by outside length, longest first.</summary>
        /// <param name="Left">One row.</param>
        /// <param name="Right">The other row.</param>
        /// <returns>The sort order.</returns>
        private static Int32 PhaseOrder
            (
            PhaseRow Left,
            PhaseRow Right
            )
        {
            return Right.OutsideM.CompareTo(Left.OutsideM);
        }

        /// <summary>
        /// Checks that consecutive published segments meet and that each long joint
        /// stays inside the drivability heading allowance.
        /// </summary>
        /// <param name="Segments">Published lifecycle in drive order.</param>
        /// <returns>The gap and heading-jump counts.</returns>
        internal static ContinuityReport MeasureContinuity
            (
            IReadOnlyList<LifecyclePlanner.Segment>? Segments
            )
        {
            ContinuityReport Report = new ContinuityReport();
            if (Segments == null)
            {
                return Report;
            }

            Double PreviousHeading = Double.NaN;
            Boolean HaveHeading = false;
            for (Int32 Index = 0; Index < Segments.Count; Index += 1)
            {
                LifecyclePlanner.Segment Segment = Segments[Index];
                if ((Segment == null) || (Segment.Points == null) || (Segment.Points.Count == 0))
                {
                    continue;
                }

                if (Index > 0)
                {
                    LifecyclePlanner.Segment Previous = Segments[Index - 1];
                    if ((Previous != null) && (Previous.Points != null) && (Previous.Points.Count > 0))
                    {
                        (Double X, Double Y) End = Previous.Points[Previous.Points.Count - 1];
                        (Double X, Double Y) Start = Segment.Points[0];
                        Double Gap = Math.Sqrt(Math.Pow(End.X - Start.X, 2.0) + Math.Pow(End.Y - Start.Y, 2.0));
                        if (Gap > 0.05)
                        {
                            Report.Gaps += 1;
                        }
                    }
                }

                if (!DrivabilityCheck.IsLongEnough(Segment.Points))
                {
                    continue;
                }

                Double Arrival = DrivabilityCheck.ArrivalRadians(Segment.Points);
                if (HaveHeading && DrivabilityCheck.HeadingJumpExceedsAllowance(PreviousHeading, Arrival))
                {
                    Report.HeadingJumps += 1;
                }

                PreviousHeading = DrivabilityCheck.DepartureRadians(Segment.Points);
                HaveHeading = true;
            }

            return Report;
        }

        /// <summary>Writes the continuity lines.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Report">Continuity counts.</param>
        private static void AppendContinuity
            (
            StringBuilder Text,
            ContinuityReport Report
            )
        {
            Text.AppendLine("continuity_gaps=" + Report.Gaps.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("continuity_heading_jumps=" + Report.HeadingJumps.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("continuity_pass=" + ((Report.Gaps == 0) && (Report.HeadingJumps == 0) ? "true" : "false"));
        }

        /// <summary>Gap and heading-jump counts for the published path.</summary>
        internal sealed class ContinuityReport
        {
            /// <summary>Gets or sets joints whose ends are more than 0.05 m apart.</summary>
            internal Int32 Gaps { get; set; }

            /// <summary>Gets or sets long joints whose heading change exceeds the drivability allowance.</summary>
            internal Int32 HeadingJumps { get; set; }
        }

        /// <summary>Writes the stretch tables.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Report">Geometry totals.</param>
        private static void AppendGeometry
            (
            StringBuilder Text,
            GeometryReport Report
            )
        {
            AppendMeasure(Text, "centreline", Report.CenterlineStretches, Report.CenterlineMetres, Report.CenterlineMaxMetres, Report.CenterlineMaxSide, Report.CenterlineHist);
            AppendMeasure(Text, "footprint", Report.FootprintStretches, Report.FootprintMetres, Report.FootprintMaxMetres, Report.FootprintMaxSide, Report.FootprintHist);
            Text.AppendLine("centreline_by_phase");
            AppendPhases(Text, Report.CenterlinePhases);
            Text.AppendLine("footprint_by_phase");
            AppendPhases(Text, Report.FootprintPhases);
            Text.AppendLine("blade_down_runs_centreline_outside=" + Report.BladeDownRunsCenterline.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("blade_down_runs_footprint_only=" + Report.BladeDownRunsFootprintOnly.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("edge_cells=" + Report.EdgeCells.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("edge_cut_bcy=" + Report.EdgeCutBcy.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine("edge_fill_bcy=" + Report.EdgeFillBcy.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine("edge_grade_bcy=" + Report.EdgeGradeBcy.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine("edge_definition=valid cell with a north, east, south, or west neighbour missing or invalid");
            Text.AppendLine("edge_volume=design supply for cut, design demand for fill, demand or else supply for grade. A cell is counted once.");
        }

        /// <summary>Writes one measure's size line and histogram.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Name">centreline or footprint.</param>
        /// <param name="Count">Stretch count.</param>
        /// <param name="Metres">Outside length.</param>
        /// <param name="MaxMetres">Farthest sample.</param>
        /// <param name="Side">Side of that sample.</param>
        /// <param name="Hist">Five bins.</param>
        private static void AppendMeasure
            (
            StringBuilder Text,
            String Name,
            Int32 Count,
            Double Metres,
            Double MaxMetres,
            String Side,
            Int32[] Hist
            )
        {
            Text.AppendLine(Name + "_stretches=" + Count.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_outside_m=" + Metres.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_max_m=" + MaxMetres.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_max_side=" + (Side ?? String.Empty));
            Text.AppendLine(Name + "_hist_lt_0_5=" + Hist[0].ToString(CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_hist_0_5_to_2=" + Hist[1].ToString(CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_hist_2_to_5=" + Hist[2].ToString(CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_hist_5_to_10=" + Hist[3].ToString(CultureInfo.InvariantCulture));
            Text.AppendLine(Name + "_hist_gt_10=" + Hist[4].ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Writes one row per phase and origin.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Rows">Rows, longest first.</param>
        private static void AppendPhases
            (
            StringBuilder Text,
            List<PhaseRow> Rows
            )
        {
            for (Int32 Index = 0; Index < Rows.Count; Index += 1)
            {
                PhaseRow Row = Rows[Index];
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0}\t{1}\t{2}\t{3}\t{4:0.######}\t{5:0.######}",
                    Row.BladeDown ? "blade-down" : "blade-up",
                    Row.Phase,
                    Row.Origin,
                    Row.Stretches,
                    Row.OutsideM,
                    Row.MaxM));
            }
        }

        /// <summary>Writes the avoidable count, the reasons, and the time delta.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Result">Finished run, for the published hours and the diesel rate.</param>
        /// <param name="Report">Avoidance totals.</param>
        private static void AppendAvoidance
            (
            StringBuilder Text,
            HaulBuilderResult Result,
            AvoidanceReport Report
            )
        {
            Text.AppendLine("blade_up_centreline_crossings=" + Report.Crossings.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("avoidable=" + Report.Avoidable.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("not_avoidable=" + Report.NotAvoidable.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("won_by_dubins=" + Report.WonByDubins.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("won_by_join=" + Report.WonByJoin.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("won_by_transit_auto=" + Report.WonByTransitAuto.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("won_by_transit_manual=" + Report.WonByTransitManual.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("forward_detour_calls=" + Report.ForwardDetourCalls.ToString(CultureInfo.InvariantCulture));
            List<String> Keys = new List<String>(Report.Reasons.Keys);
            Keys.Sort((Left, Right) => Report.Reasons[Right].CompareTo(Report.Reasons[Left]));
            Text.AppendLine("not_avoidable_reasons");
            for (Int32 Index = 0; Index < Keys.Count; Index += 1)
            {
                Text.AppendLine(Report.Reasons[Keys[Index]].ToString(CultureInfo.InvariantCulture) + "\t" + Keys[Index]);
            }

            Text.AppendLine("timing_note=" + Report.TimingNote);
            Text.AppendLine("timing_ran=" + (Report.Timed ? "yes" : "no"));
            if (Report.Timed)
            {
                Text.AppendLine("lifecycle_det_h=" + Report.BaseDetHours.ToString("0.############", CultureInfo.InvariantCulture));
                Text.AppendLine("alternative_det_h=" + Report.AltDetHours.ToString("0.############", CultureInfo.InvariantCulture));
                Text.AppendLine("added_det_h=" + Report.AddedDetHours.ToString("0.############", CultureInfo.InvariantCulture));
                Text.AppendLine("lifecycle_sched_h=" + Report.BaseSchedHours.ToString("0.############", CultureInfo.InvariantCulture));
                Text.AppendLine("alternative_sched_h=" + Report.AltSchedHours.ToString("0.############", CultureInfo.InvariantCulture));
                Text.AppendLine("added_sched_h=" + Report.AddedSchedHours.ToString("0.############", CultureInfo.InvariantCulture));
            }

            Double PublishedDet = (Result.Metrics != null) ? Result.Metrics.DeterministicHours : 0.0;
            Double PublishedCost = (Result.DieselEstimate != null) ? Result.DieselEstimate.TotalCost : 0.0;
            Double Rate = PublishedDet > 0.0 ? PublishedCost / PublishedDet : 0.0;
            Text.AppendLine("published_det_h=" + PublishedDet.ToString("0.############", CultureInfo.InvariantCulture));
            Text.AppendLine("published_diesel=" + PublishedCost.ToString("0.######", CultureInfo.InvariantCulture));
            Text.AppendLine("diesel_per_det_h=" + Rate.ToString("0.######", CultureInfo.InvariantCulture));
            if (Report.Timed)
            {
                Text.AppendLine("added_diesel=" + (Report.AddedDetHours * Rate).ToString("0.######", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>One centreline or footprint sample.</summary>
        private struct Probe
        {
            /// <summary>True when the centreline point is outside the mask.</summary>
            public Boolean CenterOut;

            /// <summary>Metres from the centreline point to the mask.</summary>
            public Double CenterDist;

            /// <summary>Side of the centreline point.</summary>
            public String CenterSide;

            /// <summary>True when the centre or either offset is outside the mask.</summary>
            public Boolean FootOut;

            /// <summary>Metres from the farther footprint point to the mask.</summary>
            public Double FootDist;

            /// <summary>Side of that footprint point.</summary>
            public String FootSide;

            /// <summary>Left offset.</summary>
            public (Double X, Double Y) Left;

            /// <summary>Right offset.</summary>
            public (Double X, Double Y) Right;
        }

        /// <summary>
        /// An open run of outside pieces.
        /// Closing is done by the caller when the segment ends. An inside piece
        /// commits the run immediately so the next outside piece starts a new stretch.
        /// </summary>
        private sealed class Stretch
        {
            /// <summary>True after at least one outside piece, until the stretch is committed.</summary>
            public Boolean Open;

            /// <summary>True once any outside piece has been added. Distinguishes a committed empty stretch.</summary>
            public Boolean Used;

            /// <summary>Outside length so far, in metres.</summary>
            public Double Metres;

            /// <summary>Farthest sample so far, in metres.</summary>
            public Double MaxM;

            /// <summary>Side of that sample.</summary>
            public String Side = String.Empty;

            /// <summary>Adds one outside piece. The first piece opens the stretch.</summary>
            /// <param name="Metres">Length to add.</param>
            /// <param name="Distance">Farthest sample on the piece.</param>
            /// <param name="Side">Side of that sample.</param>
            public void Add
                (
                Double Metres,
                Double Distance,
                String Side
                )
            {
                if (!Open)
                {
                    // A previous inside piece committed the last stretch and cleared Used.
                    Open = true;
                    Used = true;
                    this.Metres = 0.0;
                    MaxM = 0.0;
                    this.Side = String.Empty;
                }

                this.Metres += Metres;
                if (Distance > MaxM)
                {
                    MaxM = Distance;
                    this.Side = Side ?? String.Empty;
                }
            }

            /// <summary>Forgets the committed stretch so the next outside piece starts clean.</summary>
            public void Reset
                (
                )
            {
                Open = false;
                Used = false;
                Metres = 0.0;
                MaxM = 0.0;
                Side = String.Empty;
            }
        }

        /// <summary>One code path's outside stretches.</summary>
        internal sealed class PhaseRow
        {
            /// <summary>Lifecycle phase.</summary>
            public LifecyclePlanner.Phase Phase;

            /// <summary>Code path that wrote the centreline.</summary>
            public String Origin = String.Empty;

            /// <summary>True when the blade is down.</summary>
            public Boolean BladeDown;

            /// <summary>Stretch count.</summary>
            public Int32 Stretches;

            /// <summary>Outside length in metres.</summary>
            public Double OutsideM;

            /// <summary>Farthest sample in metres.</summary>
            public Double MaxM;
        }

        /// <summary>Aggregated geometry for one lifecycle.</summary>
        internal sealed class GeometryReport
        {
            /// <summary>Initializes empty histograms.</summary>
            public GeometryReport
                (
                )
            {
                CenterlineHist = new Int32[5];
                FootprintHist = new Int32[5];
                CenterlinePhases = new List<PhaseRow>();
                FootprintPhases = new List<PhaseRow>();
                BladeUpCenterlineSegments = new List<Int32>();
                CenterlineMaxSide = String.Empty;
                FootprintMaxSide = String.Empty;
            }

            /// <summary>Centreline stretch count.</summary>
            public Int32 CenterlineStretches;

            /// <summary>Centreline length outside the mask, in metres.</summary>
            public Double CenterlineMetres;

            /// <summary>Farthest centreline sample, in metres.</summary>
            public Double CenterlineMaxMetres;

            /// <summary>Side of that sample.</summary>
            public String CenterlineMaxSide;

            /// <summary>Centreline histogram. Bins are under 0.5, 0.5–2, 2–5, 5–10, and over 10.</summary>
            public Int32[] CenterlineHist;

            /// <summary>Footprint stretch count.</summary>
            public Int32 FootprintStretches;

            /// <summary>Length whose footprint leaves the mask, in metres.</summary>
            public Double FootprintMetres;

            /// <summary>Farthest footprint sample, in metres.</summary>
            public Double FootprintMaxMetres;

            /// <summary>Side of that sample.</summary>
            public String FootprintMaxSide;

            /// <summary>Footprint histogram, same bins as the centreline.</summary>
            public Int32[] FootprintHist;

            /// <summary>Centreline rows by phase and origin.</summary>
            public List<PhaseRow> CenterlinePhases;

            /// <summary>Footprint rows by phase and origin.</summary>
            public List<PhaseRow> FootprintPhases;

            /// <summary>Cut, fill, or grade runs whose centreline leaves the mask.</summary>
            public Int32 BladeDownRunsCenterline;

            /// <summary>Cut, fill, or grade runs whose centreline stays in and whose footprint leaves.</summary>
            public Int32 BladeDownRunsFootprintOnly;

            /// <summary>Distinct edge cells those runs enter.</summary>
            public Int32 EdgeCells;

            /// <summary>Design cut on those edge cells, bank cubic yards.</summary>
            public Double EdgeCutBcy;

            /// <summary>Design fill on those edge cells, bank cubic yards.</summary>
            public Double EdgeFillBcy;

            /// <summary>Design volume on grade edge cells, bank cubic yards.</summary>
            public Double EdgeGradeBcy;

            /// <summary>Indexes of blade-up segments whose centreline leaves the mask.</summary>
            public List<Int32> BladeUpCenterlineSegments;
        }

        /// <summary>Avoidable crossings and the time to replace all of them.</summary>
        internal sealed class AvoidanceReport
        {
            /// <summary>Initializes an empty reason map.</summary>
            public AvoidanceReport
                (
                )
            {
                Reasons = new Dictionary<String, Int32>();
                TimingNote = String.Empty;
            }

            /// <summary>Blade-up segments whose centreline leaves the mask.</summary>
            public Int32 Crossings;

            /// <summary>Crossings an existing builder can keep inside the mask.</summary>
            public Int32 Avoidable;

            /// <summary>Crossings no existing builder can keep inside the mask.</summary>
            public Int32 NotAvoidable;

            /// <summary>Avoidable crossings whose shortest path was a Dubins word.</summary>
            public Int32 WonByDubins;

            /// <summary>Avoidable crossings whose shortest path was the join repair.</summary>
            public Int32 WonByJoin;

            /// <summary>Avoidable crossings whose shortest path was an automatic transit.</summary>
            public Int32 WonByTransitAuto;

            /// <summary>Avoidable crossings whose shortest path was a manual assist.</summary>
            public Int32 WonByTransitManual;

            /// <summary>Forward-detour searches this measurement started.</summary>
            public Int64 ForwardDetourCalls;

            /// <summary>Refusal counts by reason.</summary>
            public Dictionary<String, Int32> Reasons;

            /// <summary>True when the hour delta was computed.</summary>
            public Boolean Timed;

            /// <summary>How the clock was run, or why it was not.</summary>
            public String TimingNote;

            /// <summary>Deterministic hours of the published lifecycle, from this clock.</summary>
            public Double BaseDetHours;

            /// <summary>Deterministic hours after every avoidable leg is replaced.</summary>
            public Double AltDetHours;

            /// <summary>Alternative minus published, deterministic hours.</summary>
            public Double AddedDetHours;

            /// <summary>Scheduled hours of the published lifecycle, from this clock.</summary>
            public Double BaseSchedHours;

            /// <summary>Scheduled hours after every avoidable leg is replaced.</summary>
            public Double AltSchedHours;

            /// <summary>Alternative minus published, scheduled hours.</summary>
            public Double AddedSchedHours;
        }

        /// <summary>One in-field replacement. The parts are what the clock drives.</summary>
        private sealed class Choice
        {
            /// <summary>Builds a one-polyline choice. The segment identity is filled by the caller before the clock.</summary>
            /// <param name="Name">Builder name.</param>
            /// <param name="Points">Centreline.</param>
            /// <param name="Phase">Phase to keep.</param>
            /// <param name="Manual">True for an operator alignment.</param>
            public Choice
                (
                String Name,
                List<(Double X, Double Y)> Points,
                LifecyclePlanner.Phase Phase,
                Boolean Manual
                )
            {
                this.Name = Name;
                LengthM = 0.0;
                for (Int32 Index = 1; Index < Points.Count; Index += 1)
                {
                    Double Dx = Points[Index].X - Points[Index - 1].X;
                    Double Dy = Points[Index].Y - Points[Index - 1].Y;
                    LengthM += Math.Sqrt((Dx * Dx) + (Dy * Dy));
                }

                // The segment shell is completed in Materialize, once the source leg is known.
                PendingPoints = Points;
                PendingPhase = Phase;
                PendingManual = Manual;
                Parts = new List<LifecyclePlanner.Segment>();
            }

            /// <summary>Builds a multi-leg choice that is already segmented.</summary>
            /// <param name="Name">Builder name.</param>
            /// <param name="Parts">Legs.</param>
            /// <param name="LengthM">Centreline length in metres.</param>
            public Choice
                (
                String Name,
                List<LifecyclePlanner.Segment> Parts,
                Double LengthM
                )
            {
                this.Name = Name;
                this.Parts = Parts;
                this.LengthM = LengthM;
                PendingPoints = null;
                PendingManual = false;
            }

            /// <summary>Builder name.</summary>
            public String Name { get; }

            /// <summary>Replacement legs. Empty until a one-polyline choice is materialized.</summary>
            public List<LifecyclePlanner.Segment> Parts { get; }

            /// <summary>Centreline length in metres.</summary>
            public Double LengthM { get; }

            /// <summary>Polyline waiting for the source segment's route number. Null when the legs are already built.</summary>
            private List<(Double X, Double Y)>? PendingPoints;

            /// <summary>Phase for <see cref="PendingPoints"/>.</summary>
            private LifecyclePlanner.Phase PendingPhase;

            /// <summary>True when <see cref="PendingPoints"/> is an operator alignment.</summary>
            private Boolean PendingManual;

            /// <summary>
            /// Fills <see cref="Parts"/> from the pending polyline.
            /// A multi-leg choice is already filled.
            /// </summary>
            /// <param name="Source">Published leg. Supplies the route number and the load.</param>
            public void Materialize
                (
                LifecyclePlanner.Segment Source
                )
            {
                if (PendingPoints == null)
                {
                    return;
                }

                LifecyclePlanner.Phase Phase = PendingManual ? LifecyclePlanner.Phase.ManualAssist : PendingPhase;
                Parts.Add(CopySegment(Source, Phase, PendingPoints));
                PendingPoints = null;
            }
        }
    }
}

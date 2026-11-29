using System;
using System.Collections.Generic;
using System.Linq;

using HaulBuilder;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Verifies forward-only detours and explicit operator-alignment transit fallback.
    /// </summary>
    public sealed class TransitPlannerTests
    {
        /// <summary>
        /// Verifies an opposing endpoint heading is reached without a cusp or reverse maneuver.
        /// </summary>
        [Fact]
        public void Connect_OpposingEndpointHeading_UsesForwardOnlyCurve
            (
            )
        {
            Grid Grid = MakeGrid(30, 20, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(5.5, 10.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(20.5, 10.5, 270.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 5.0, Constants.HALF_SCALE, Grid, true, 30.0, 1.0, true);

            Assert.True(Result.Success, Result.FailureReason);
            Assert.False(Result.OperatorAlignmentRequired);
            Assert.StartsWith("AUTO_", Result.Mode, StringComparison.Ordinal);
            Assert.Equal(0.0, Result.ManualAssistDistanceM, 9);
            Assert.Single(Result.Legs);
            Assert.False(Result.Legs[0].OperatorAlignmentRequired);
            Assert.True(Result.Points.Count > 2);
            Assert.True(MaximumInteriorDeflectionDeg(Result.Points) < 90.0);
            Assert.All(Result.Points,
                Point => Assert.True(Grid.ContainsWorldXy(Point.X, Point.Y)));
        }

        /// <summary>
        /// Verifies a coincident grade turnaround near an edge takes a longer forward loop
        /// through open field space instead of using a three-point reversal.
        /// </summary>
        [Fact]
        public void Connect_CoincidentOpposingHeading_UsesForwardOnlyDetour
            (
            )
        {
            Grid Grid = MakeGrid(50, 30, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(12.5, 1.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(12.5, 1.5, 270.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 5.0, Constants.QUARTER_SCALE, Grid, true, 14.0, 1.0, true);

            Assert.True(Result.Success, Result.FailureReason);
            Assert.False(Result.OperatorAlignmentRequired);
            Assert.Equal("AUTO_FORWARD_DETOUR", Result.Mode);
            Assert.True(Result.LengthM > 2.0 * Math.PI * 5.0);
            Assert.True(MaximumInteriorDeflectionDeg(Result.Points) < 90.0);
            Assert.True(MinimumObservedRadiusM(Result.Points) >= 5.0 * 0.99);
            Assert.Equal((Start.X, Start.Y), Result.Points[0]);
            Assert.Equal((End.X, End.Y), Result.Points[Result.Points.Count - 1]);
            Assert.All(Result.Points,
                Point => Assert.True(Grid.ContainsWorldXy(Point.X, Point.Y)));
        }

        /// <summary>
        /// Verifies identical field-scoped connector queries reuse the immutable
        /// result instead of repeating geometric search.
        /// </summary>
        [Fact]
        public void Connect_IdenticalQuery_ReusesCachedResult
            (
            )
        {
            Grid Grid = MakeGrid(30, 20, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(5.5, 10.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(20.5, 10.5, 90.0);

            TransitPlanner.Result First =
                TransitPlanner.Connect(
                    Start, End, 5.0, Constants.HALF_SCALE, Grid, true, 30.0, 1.0, true);
            TransitPlanner.Result Second =
                TransitPlanner.Connect(
                    Start, End, 5.0, Constants.HALF_SCALE, Grid, true, 30.0, 1.0, true);

            // A reference match proves the second call came from the field cache.
            Assert.Same(First, Second);
        }

        /// <summary>Returns the largest sampled heading change within a polyline.</summary>
        private static Double MaximumInteriorDeflectionDeg
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double MaximumDeg = 0.0;
            for (Int32 Index = 1; Index + 1 < Points.Count; Index += 1)
            {
                (Double X, Double Y) Before = Points[Index - 1];
                (Double X, Double Y) Point = Points[Index];
                (Double X, Double Y) After = Points[Index + 1];
                Double InX = Point.X - Before.X;
                Double InY = Point.Y - Before.Y;
                Double OutX = After.X - Point.X;
                Double OutY = After.Y - Point.Y;
                Double Denominator = Math.Sqrt((InX * InX) + (InY * InY))
                    * Math.Sqrt((OutX * OutX) + (OutY * OutY));
                if (Denominator <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE) continue;
                Double Cos = Math.Clamp(
                    ((InX * OutX) + (InY * OutY)) / Denominator,
                    -1.0,
                    1.0);
                MaximumDeg = Math.Max(MaximumDeg, Math.Acos(Cos) * Constants.DEGREES_PER_HALF_TURN / Math.PI);
            }
            return MaximumDeg;
        }

        /// <summary>Returns the smallest non-collinear circumradius in a polyline.</summary>
        private static Double MinimumObservedRadiusM
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double MinimumM = Double.PositiveInfinity;
            for (Int32 Index = 1; Index + 1 < Points.Count; Index += 1)
            {
                Double A = Distance(Points[Index - 1], Points[Index]);
                Double B = Distance(Points[Index], Points[Index + 1]);
                Double C = Distance(Points[Index - 1], Points[Index + 1]);
                Double Cross = Math.Abs(
                    ((Points[Index].X - Points[Index - 1].X)
                        * (Points[Index + 1].Y - Points[Index - 1].Y))
                    - ((Points[Index].Y - Points[Index - 1].Y)
                        * (Points[Index + 1].X - Points[Index - 1].X)));
                if (Cross <= Constants.NUMERIC_COMPARISON_TOLERANCE) continue;
                MinimumM = Math.Min(MinimumM, (A * B * C) / (2.0 * Cross));
            }
            return MinimumM;
        }

        /// <summary>How far the connector's first step is from the start heading.</summary>
        /// <param name="Points">Connector in drive order.</param>
        /// <param name="HeadingDeg">Compass heading the machine already holds.</param>
        /// <returns>Degrees from 0 to 180.</returns>
        private static Double DepartureGapDeg
            (
            List<(Double X, Double Y)> Points,
            Double HeadingDeg
            )
        {
            Double Dx = Points[1].X - Points[0].X;
            Double Dy = Points[1].Y - Points[0].Y;
            Double Chord = (Math.Atan2(Dx, Dy) * 180.0 / Math.PI + 360.0) % 360.0;
            return HeadingGapDeg(Chord, HeadingDeg);
        }

        /// <summary>Smallest angle between two compass headings.</summary>
        /// <param name="First">First heading in degrees.</param>
        /// <param name="Second">Second heading in degrees.</param>
        /// <returns>Degrees from 0 to 180.</returns>
        private static Double HeadingGapDeg
            (
            Double First,
            Double Second
            )
        {
            Double Gap = Math.Abs(First - Second) % 360.0;
            if (Gap > 180.0)
            {
                Gap = 360.0 - Gap;
            }

            return Gap;
        }

        /// <summary>Returns Euclidean distance between two points.</summary>
        private static Double Distance
            (
            (Double X, Double Y) First,
            (Double X, Double Y) Second
            )
        {
            Double Dx = Second.X - First.X;
            Double Dy = Second.Y - First.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>
        /// Verifies one aligned endpoint does not excuse an opposing heading at the other endpoint.
        /// </summary>
        [Fact]
        public void Connect_AlignedStartWithOpposingEnd_FailsSmallCorrectionLimit
            (
            )
        {
            Grid Grid = MakeGrid(50, 10, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(5.5, 5.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(35.5, 5.5, 270.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 5.0, Constants.HALF_SCALE, Grid, true, 20.0);

            Assert.False(Result.Success);
            Assert.Contains("heading correction", Result.FailureReason, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Result.Legs);
        }

        /// <summary>
        /// Verifies a small heading correction is emitted as a smooth automatic bend.
        /// </summary>
        [Fact]
        public void Connect_SlightHeadingChange_UsesAutomaticBend
            (
            )
        {
            Grid Grid = MakeGrid(40, 20, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(5.5, 8.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(30.5, 10.5, 85.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 5.0, Constants.QUARTER_SCALE, Grid, true, 8.0);

            Assert.True(Result.Success, Result.FailureReason);
            Assert.False(Result.OperatorAlignmentRequired);
            Assert.StartsWith("AUTO_", Result.Mode, StringComparison.Ordinal);
            Assert.Equal(0.0, Result.ManualAssistDistanceM, 9);
            Assert.All(Result.Points,
                Point => Assert.True(Grid.ContainsWorldXy(Point.X, Point.Y)));
        }

        /// <summary>
        /// Verifies a nearby pose whose chord is off the headings leaves on the
        /// start heading. A straight jog there would be a heading jump.
        /// </summary>
        [Fact]
        public void Connect_NearbyAlignedPoses_UseShortAlignmentJog
            (
            )
        {
            Grid Grid = MakeGrid(40, 30, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(20.0, 15.0, 270.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(19.0, 15.23, 275.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 3.4, 0.1, Grid, true, 8.0);

            // The chord is about 13° off both headings. A straight jog would
            // be a heading jump, so the connector has to leave on the start heading.
            Assert.True(Result.Success, Result.FailureReason);
            Assert.False(Result.OperatorAlignmentRequired);
            Assert.True(
                DepartureGapDeg(Result.Points, Start.HeadingDeg) <= 8.0,
                Result.Mode);
            Assert.Equal((Start.X, Start.Y), Result.Points[0]);
            Assert.Equal((End.X, End.Y), Result.Points[Result.Points.Count - 1]);
            Assert.All(Result.Points,
                Point => Assert.True(Grid.ContainsWorldXy(Point.X, Point.Y)));
        }

        /// <summary>
        /// Verifies a southbound corridor whose chord is well off the headings
        /// leaves on the heading already held. The straight jog is a heading jump.
        /// </summary>
        [Fact]
        public void Connect_CorridorRightJog_PrefersShortAlignmentJogOverFullCircle
            (
            )
        {
            const Double RadiusM = 7.62;
            Grid Grid = MakeGrid(80, 80, null);
            // Intent: scaled copy of route-7 fill-conn poses (Δ≈(-2.6,-4.9), both h=180).
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(40.0, 50.0, 180.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(37.4, 45.1, 180.0);

            ConnectorPlanner.Result Exact = ConnectorPlanner.Connect(
                Start, End, RadiusM, 0.5, Grid);
            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, RadiusM, 0.5, Grid, true, 8.0);

            Double DirectM = Math.Sqrt(
                ((End.X - Start.X) * (End.X - Start.X))
                + ((End.Y - Start.Y) * (End.Y - Start.Y)));
            Assert.True(Exact.Success, Exact.FailureReason);
            Assert.True(
                Exact.LengthM > (DirectM + (Math.PI * RadiusM)),
                String.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "exact len {0:F1} word={1} should waste ≥ half-turn vs direct {2:F1}",
                    Exact.LengthM,
                    Exact.Word,
                    DirectM));
            // The straight chord is about 28° off the southbound headings.
            // That jog is a heading jump. The connector leaves on the heading
            // the machine already holds, which is the longer turning-circle path.
            Assert.True(Result.Success, Result.FailureReason);
            Assert.True(
                DepartureGapDeg(Result.Points, Start.HeadingDeg) <= 8.0,
                String.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    "mode {0} leaves {1:F1}° off the start heading",
                    Result.Mode,
                    DepartureGapDeg(Result.Points, Start.HeadingDeg)));
        }

        /// <summary>
        /// Sweeps nearby pose combinations. A jog inside the join tolerance stays
        /// short. A larger miss has to leave on the start heading, and may loop.
        /// </summary>
        [Fact]
        public void Connect_ShortAlignedPoseSweep_NeverReturnsGrossLoop
            (
            )
        {
            const Double RADIUS_M = 3.4;
            Grid Grid = MakeGrid(100, 100, null);
            Double[] DistancesM = { 0.6, 1.0, 1.4 };
            Double[] HeadingOffsetsDeg = { -14.0, -10.0, -5.0, 0.0, 5.0, 10.0, 14.0 };
            Int32 Cases = 0;
            for (Double TravelHeadingDeg = 0.0;
                TravelHeadingDeg < Constants.DEGREES_PER_TURN;
                TravelHeadingDeg += 15.0)
            {
                Double TravelRad = TravelHeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
                foreach (Double DistanceM in DistancesM)
                {
                    ConnectorPlanner.Pose StartPosition =
                        new ConnectorPlanner.Pose(50.0, 50.0, 0.0);
                    Double EndX = StartPosition.X + (Math.Sin(TravelRad) * DistanceM);
                    Double EndY = StartPosition.Y + (Math.Cos(TravelRad) * DistanceM);
                    foreach (Double StartOffsetDeg in HeadingOffsetsDeg)
                    {
                        foreach (Double EndOffsetDeg in HeadingOffsetsDeg)
                        {
                            ConnectorPlanner.Pose Start =
                                new ConnectorPlanner.Pose(
                                    StartPosition.X,
                                    StartPosition.Y,
                                    TravelHeadingDeg + StartOffsetDeg);
                            ConnectorPlanner.Pose End =
                                new ConnectorPlanner.Pose(
                                    EndX,
                                    EndY,
                                    TravelHeadingDeg + EndOffsetDeg);
                            TransitPlanner.Result Result =
                                TransitPlanner.Connect(
                                    Start, End, RADIUS_M, 0.1, Grid, true, 8.0);
                            Double MaximumReasonableM = Math.Max(
                                4.0 * DistanceM,
                                2.0 * RADIUS_M);
                            Assert.True(Result.Success, Result.FailureReason);
                            Double ChordDeg = (Math.Atan2(EndX - Start.X, EndY - Start.Y)
                                * 180.0 / Math.PI + 360.0) % 360.0;
                            Double StartGap = HeadingGapDeg(Start.HeadingDeg, ChordDeg);
                            Double EndGap = HeadingGapDeg(End.HeadingDeg, ChordDeg);
                            // A jog inside the join tolerance stays short. A larger
                            // miss cannot be a straight kink, so the legal path may loop.
                            if ((StartGap <= 8.0) && (EndGap <= 8.0))
                            {
                                Assert.True(
                                    Result.LengthM <= MaximumReasonableM + Constants.NUMERIC_COMPARISON_TOLERANCE,
                                    String.Format(
                                        System.Globalization.CultureInfo.InvariantCulture,
                                        "heading={0:F0} start_offset={1:F0} end_offset={2:F0} distance={3:F1} mode={4} length={5:F2} limit={6:F2}",
                                        TravelHeadingDeg,
                                        StartOffsetDeg,
                                        EndOffsetDeg,
                                        DistanceM,
                                        Result.Mode,
                                        Result.LengthM,
                                        MaximumReasonableM));
                            }
                            else
                            {
                                Assert.True(
                                    DepartureGapDeg(Result.Points, Start.HeadingDeg) <= 8.0,
                                    String.Format(
                                        System.Globalization.CultureInfo.InvariantCulture,
                                        "heading={0:F0} start_offset={1:F0} end_offset={2:F0} distance={3:F1} mode={4} leaves off heading",
                                        TravelHeadingDeg,
                                        StartOffsetDeg,
                                        EndOffsetDeg,
                                        DistanceM,
                                        Result.Mode));
                            }
                            Cases += 1;
                        }
                    }
                }
            }
            Assert.Equal(3528, Cases);
        }

        /// <summary>
        /// Verifies a blocked chord is routed through valid cells and remains explicitly assisted.
        /// </summary>
        [Fact]
        public void Connect_RoutesAroundInvalidCellsWithoutLeavingField
            (
            )
        {
            List<(Int32 Bx, Int32 By)> Invalid = new List<(Int32 Bx, Int32 By)>();
            for (Int32 By = 0; By < 8; By += 1)
            {
                if (By != 6) Invalid.Add((10, By));
            }
            Grid Grid = MakeGrid(25, 10, Invalid);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(3.5, 3.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(20.5, 3.5, 90.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 3.0, Constants.QUARTER_SCALE, Grid, true, 8.0);

            Assert.True(Result.Success, Result.FailureReason);
            Assert.True(Result.OperatorAlignmentRequired);
            Assert.Equal("OPERATOR_ALIGN_ROUTED_HYBRID", Result.Mode);
            Assert.True(Result.LengthM > 17.0);
            Assert.InRange(Result.ManualAssistDistanceM, 0.0, Result.LengthM);
            Assert.Contains(Result.Legs, Leg => Leg.OperatorAlignmentRequired);
            Assert.Contains(Result.Legs, Leg => !Leg.OperatorAlignmentRequired);
            Assert.All(Result.Legs.Where(Leg => Leg.OperatorAlignmentRequired), Leg =>
                Assert.True(PolylineLength(Leg.Points) <= 8.0 + Constants.NUMERIC_COMPARISON_TOLERANCE));
            Assert.All(Result.Points, Point => Assert.True(Grid.ContainsWorldXy(Point.X, Point.Y)));
        }

        /// <summary>
        /// Verifies a shallow obstacle detour is rounded and remains automatic.
        /// </summary>
        [Fact]
        public void Connect_ShallowRoutedBend_DoesNotRequireManualAssist
            (
            )
        {
            List<(Int32 Bx, Int32 By)> Invalid = new List<(Int32 Bx, Int32 By)>();
            for (Int32 By = 0; By < 10; By += 1)
            {
                if ((By < 3) || (By > 5)) Invalid.Add((10, By));
            }
            Grid Grid = MakeGrid(25, 10, Invalid);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(3.5, 3.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(20.5, 3.5, 90.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 3.0, Constants.QUARTER_SCALE, Grid, true, 8.0);

            Assert.True(Result.Success, Result.FailureReason);
            Assert.False(Result.OperatorAlignmentRequired);
            Assert.StartsWith("AUTO_", Result.Mode, StringComparison.Ordinal);
            Assert.Equal(0.0, Result.ManualAssistDistanceM, 9);
            Assert.All(Result.Points,
                Point => Assert.True(Grid.ContainsWorldXy(Point.X, Point.Y)));
        }

        /// <summary>Computes polyline length for manual-assist assertions.</summary>
        private static Double PolylineLength
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double TotalM = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                TotalM += Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }
            return TotalM;
        }

        /// <summary>
        /// Verifies a positional fallback fails rather than exceeding its manual-assist limit.
        /// </summary>
        [Fact]
        public void Connect_ManualAssistBeyondLimit_FailsExplicitly
            (
            )
        {
            Grid Grid = MakeGrid(30, 10, null);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(5.5, 5.5, 90.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(15.5, 5.5, 270.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 5.0, Constants.HALF_SCALE, Grid, true, 8.0);

            Assert.False(Result.Success);
            Assert.Contains("exceeds", Result.FailureReason, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(Result.Legs);
        }

        /// <summary>
        /// Verifies an edge turnaround may use no more than one cell of outer-field space and is wholly manual.
        /// </summary>
        [Fact]
        public void Connect_EdgeTurn_UsesOneCellExteriorAllowanceAndFlagsManual
            (
            )
        {
            List<(Int32 Bx, Int32 By)> Invalid = new List<(Int32 Bx, Int32 By)>();
            for (Int32 By = 1; By < 5; By += 1)
            {
                for (Int32 Bx = 0; Bx < 30; Bx += 1)
                {
                    Invalid.Add((Bx, By));
                }
            }
            Grid Grid = MakeGrid(30, 5, Invalid);
            ConnectorPlanner.Pose Start =
                new ConnectorPlanner.Pose(5.5, Constants.HALF_SCALE, 270.0);
            ConnectorPlanner.Pose End =
                new ConnectorPlanner.Pose(15.5, Constants.HALF_SCALE, 90.0);

            TransitPlanner.Result Result = TransitPlanner.Connect(
                Start, End, 0.75, 0.10, Grid, true, 2.0, 1.0);

            Assert.True(Result.Success, Result.FailureReason);
            Assert.True(Result.LeavesField);
            Assert.True(Result.OperatorAlignmentRequired);
            Assert.Equal("EXTERIOR_MANUAL_CURVE", Result.Mode);
            Assert.Single(Result.Legs);
            Assert.True(Result.Legs[0].OperatorAlignmentRequired);
            FieldEdgePolicy Policy = new FieldEdgePolicy(Grid, 1.0);
            Assert.Contains(Result.Points,
                Point => Policy.IsPermittedExterior(Point.X, Point.Y));
            Assert.All(Result.Points, Point => Assert.True(
                Policy.ContainsWithExteriorAllowance(Point.X, Point.Y)));
            Assert.All(Result.Points.Where(Point => !Grid.ContainsWorldXy(Point.X, Point.Y)),
                Point => Assert.True(
                    Policy.DistanceToNearestValidCellM(Point.X, Point.Y)
                    <= Grid.GridSizeM + Constants.NUMERIC_COMPARISON_TOLERANCE));
        }

        /// <summary>
        /// Creates a raw field with optional invalid cells.
        /// </summary>
        private static Grid MakeGrid
            (
            Int32 Width,
            Int32 Height,
            List<(Int32 Bx, Int32 By)>? Invalid
            )
        {
            Boolean[,] Valid = new Boolean[Height, Width];
            for (Int32 By = 0; By < Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    Valid[By, Bx] = true;
                }
            }
            if (Invalid != null)
            {
                foreach ((Int32 Bx, Int32 By) Cell in Invalid)
                {
                    Valid[Cell.By, Cell.Bx] = false;
                }
            }
            return new Grid(
                1.0,
                Width,
                Height,
                0.0,
                0.0,
                12,
                true,
                0.0,
                0.0,
                new Double[Height, Width],
                new Double[Height, Width],
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }
    }
}

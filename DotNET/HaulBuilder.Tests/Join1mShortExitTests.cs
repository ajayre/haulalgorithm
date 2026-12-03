namespace HaulBuilder.Tests
{
    /// <summary>
    /// Join1m keeps a short exit only where a manual assist or a grade turn would meet the work at an angle.
    /// Current still drops nothing, because the exit was already there.
    /// </summary>
    public sealed class Join1mShortExitTests
    {
        /// <summary>
        /// Without Join1m, a stub exit stays a stub and the assist still meets the fill.
        /// </summary>
        [Fact]
        public void Current_LeavesTheStubExit
            (
            )
        {
            Grid Field = MakeGrid(80);
            List<LifecyclePlanner.Segment> Segments = AssistCase();
            LifecycleJoinRepair.Apply(Segments, 6.0, Field);
            Assert.True(Length(Segments[1].Points) < 0.05);
            List<DrivabilityIssue> Issues = DrivabilityCheck.Check(Lifecycle(Segments), 6.0);
            Assert.Contains(Issues, Issue => Issue.Warning.Contains("where Fill meets", StringComparison.Ordinal));
        }

        /// <summary>
        /// Join1m puts the assist angle on a short exit, so the fill itself is not the segment that jumps.
        /// </summary>
        [Fact]
        public void Join1m_KeepsAShortExitBeforeAManualAssist
            (
            )
        {
            Grid Field = MakeGrid(80);
            List<LifecyclePlanner.Segment> Segments = AssistCase();
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Options.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(Options))
            {
                LifecycleJoinRepair.Apply(Segments, 6.0, Field);
            }

            LifecyclePlanner.Segment Exit = Segments.Find(Segment => Segment.Phase == LifecyclePlanner.Phase.ExitFill)
                ?? throw new InvalidOperationException("The short exit was not kept.");
            Double ExitM = Length(Exit.Points);
            Assert.True(ExitM >= 0.2);
            Assert.True(ExitM <= 1.0 + 1e-6);
            List<DrivabilityIssue> Issues = DrivabilityCheck.Check(Lifecycle(Segments), 6.0);
            Assert.DoesNotContain(Issues, Issue => Issue.Warning.Contains("where Fill meets", StringComparison.Ordinal));
            Assert.DoesNotContain(Issues, Issue => Issue.Warning.Contains("where Cut meets", StringComparison.Ordinal));
        }

        /// <summary>
        /// A grade turn that arrives backwards onto a 1 m lineup is rebuilt from the short exit.
        /// The join allowance is the same one the drivability check uses.
        /// </summary>
        [Fact]
        public void Join1m_RebuildsAGradeTurnThatMeetsTheLineup
            (
            )
        {
            Grid Field = MakeGrid(80);
            List<LifecyclePlanner.Segment> Segments = GradeCase();
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Options.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(Options))
            {
                LifecycleJoinRepair.Apply(Segments, 6.0, Field);
            }

            List<DrivabilityIssue> Issues = DrivabilityCheck.Check(Lifecycle(Segments), 6.0);
            Assert.DoesNotContain(
                Issues,
                Issue => Issue.Warning.Contains("TurnToGrade meets LineupGrade", StringComparison.Ordinal));
            Assert.DoesNotContain(Issues, Issue => Issue.Warning.Contains("where Fill meets", StringComparison.Ordinal));
        }

        /// <summary>
        /// Join1m with no room for a grade entry leaves the reversed grade on the fill end.
        /// The turnaround has to be rebuilt there. The fill and the grade stay put.
        /// </summary>
        [Fact]
        public void Join1m_RebuildsAGradeThatMeetsTheFill
            (
            )
        {
            Grid Field = MakeGrid(80);
            List<LifecyclePlanner.Segment> Segments = GradeOnTheFillEnd();
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Options.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(Options))
            {
                LifecycleJoinRepair.Apply(Segments, 6.0, Field);
            }

            List<DrivabilityIssue> Issues = DrivabilityCheck.Check(Lifecycle(Segments), 6.0);
            Assert.DoesNotContain(Issues, Issue => Issue.Warning.Contains("where Fill meets", StringComparison.Ordinal));
            Assert.Contains(Segments, Segment => Segment.Phase == LifecyclePlanner.Phase.Grade);
            LifecyclePlanner.Segment? Grade = Segments.Find(Segment => Segment.Phase == LifecyclePlanner.Phase.Grade);
            Assert.NotNull(Grade);
            Assert.Equal((500040.0, 4000040.0), Grade.Points[0]);
        }

        /// <summary>
        /// The cross-road grade join sits on the west boundary, facing back along a one-metre grade.
        /// The turnaround still has to be drivable. The fill end and the grade start stay put.
        /// </summary>
        [Fact]
        public void Join1m_RebuildsAGradeTurnOnTheWestEdge
            (
            )
        {
            (Double X, Double Y) End = (703816.976, 4035869.127);
            Grid Field = MakeGrid(80, 703817.0, 4035830.0);
            List<LifecyclePlanner.Segment> Segments = new List<LifecyclePlanner.Segment>
            {
                Segment(LifecyclePlanner.Phase.Fill, true, (703826.976, End.Y), End),
                Segment(LifecyclePlanner.Phase.ExitFill, false, End, End),
                Segment(LifecyclePlanner.Phase.TurnToGrade, false, End, End),
                Segment(LifecyclePlanner.Phase.LineupGrade, false, End, End),
                Segment(LifecyclePlanner.Phase.Grade, true, End, (703817.976, End.Y)),
            };
            HaulBuilderOptions Options = new HaulBuilderOptions();
            Options.EntryLineupFt = LineupLengths.JOIN_ENTRY_FT;
            Options.ExitStraightFt = 0.0;
            using (SmallLoadRules.Push(Options))
            using (LeaveField.Push(false))
            {
                LifecycleJoinRepair.Apply(Segments, DubinsConnector.DefaultRadiusM, Field);
            }

            List<DrivabilityIssue> Issues = DrivabilityCheck.Check(Lifecycle(Segments), DubinsConnector.DefaultRadiusM);
            Assert.DoesNotContain(Issues, Issue => Issue.Warning.Contains("where Fill meets", StringComparison.Ordinal));
        }

        /// <summary>Fill, a zero exit, and a manual assist that leaves at a right angle.</summary>
        /// <returns>The segments.</returns>
        private static List<LifecyclePlanner.Segment> AssistCase
            (
            )
        {
            (Double X, Double Y) End = (500040.0, 4000040.0);
            return new List<LifecyclePlanner.Segment>
            {
                Segment(LifecyclePlanner.Phase.Fill, true, (500040.0, 4000030.0), End),
                Segment(LifecyclePlanner.Phase.ExitFill, false, End, End),
                Segment(LifecyclePlanner.Phase.ManualAssist, false, End, (500055.0, 4000040.0)),
            };
        }

        /// <summary>
        /// Fill with no exit, a one-metre straight onto the grade entry, and a lineup that faces back down that straight.
        /// </summary>
        /// <returns>The segments.</returns>
        private static List<LifecyclePlanner.Segment> GradeCase
            (
            )
        {
            (Double X, Double Y) End = (500040.0, 4000040.0);
            (Double X, Double Y) Ahead = (500040.0, 4000041.0);
            return new List<LifecyclePlanner.Segment>
            {
                Segment(LifecyclePlanner.Phase.Fill, true, (500040.0, 4000030.0), End),
                Segment(LifecyclePlanner.Phase.ExitFill, false, End, End),
                Segment(LifecyclePlanner.Phase.TurnToGrade, false, End, Ahead),
                Segment(LifecyclePlanner.Phase.LineupGrade, false, Ahead, End),
            };
        }

        /// <summary>
        /// Fill that ends where the grade starts, facing back down the fill.
        /// The exit and the grade lineup are stubs, which is what Join1m leaves at a field edge.
        /// </summary>
        /// <returns>The segments.</returns>
        private static List<LifecyclePlanner.Segment> GradeOnTheFillEnd
            (
            )
        {
            (Double X, Double Y) End = (500040.0, 4000040.0);
            (Double X, Double Y) Start = (500040.0, 4000030.0);
            return new List<LifecyclePlanner.Segment>
            {
                Segment(LifecyclePlanner.Phase.Fill, true, Start, End),
                Segment(LifecyclePlanner.Phase.ExitFill, false, End, End),
                Segment(LifecyclePlanner.Phase.LineupGrade, false, End, End),
                Segment(LifecyclePlanner.Phase.Grade, true, End, Start),
            };
        }

        /// <summary>One segment with a route number so the drivability check reads it.</summary>
        /// <param name="Phase">Phase.</param>
        /// <param name="BladeDown">True when the blade is down.</param>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <returns>The segment.</returns>
        private static LifecyclePlanner.Segment Segment
            (
            LifecyclePlanner.Phase Phase,
            Boolean BladeDown,
            (Double X, Double Y) From,
            (Double X, Double Y) To
            )
        {
            LifecyclePlanner.Segment Piece = new LifecyclePlanner.Segment(
                Phase,
                BladeDown,
                new List<(Double X, Double Y)>
                {
                    From,
                    To,
                });
            Piece.RouteNumber = 1;
            return Piece;
        }

        /// <summary>Wraps segments the way the check expects.</summary>
        /// <param name="Segments">Lifecycle.</param>
        /// <returns>A successful result.</returns>
        private static LifecyclePlanner.Result Lifecycle
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            return new LifecyclePlanner.Result(true, Segments, 0, 0.0, String.Empty);
        }

        /// <summary>Centreline length.</summary>
        /// <param name="Points">Points in order.</param>
        /// <returns>Metres.</returns>
        private static Double Length
            (
            List<(Double X, Double Y)> Points
            )
        {
            Double Total = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Total += Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }

            return Total;
        }

        /// <summary>
        /// Builds a flat grid of one-metre cells.
        /// </summary>
        /// <param name="Size">Width and height in cells.</param>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            Int32 Size
            )
        {
            return MakeGrid(Size, 500000.0, 4000000.0);
        }

        /// <summary>
        /// Builds a flat grid of one-metre cells with the given south-west corner.
        /// </summary>
        /// <param name="Size">Width and height in cells.</param>
        /// <param name="MinX">West edge, metres.</param>
        /// <param name="MinY">South edge, metres.</param>
        /// <returns>The grid.</returns>
        private static Grid MakeGrid
            (
            Int32 Size,
            Double MinX,
            Double MinY
            )
        {
            Boolean[,] Valid = new Boolean[Size, Size];
            Double[,] Existing = new Double[Size, Size];
            Double[,] Target = new Double[Size, Size];
            for (Int32 By = 0; By < Size; By += 1)
            {
                for (Int32 Bx = 0; Bx < Size; Bx += 1)
                {
                    Valid[By, Bx] = true;
                }
            }

            return new Grid(
                1.0,
                Size,
                Size,
                MinX,
                MinY,
                12,
                true,
                0.0,
                0.0,
                Existing,
                Target,
                Valid,
                1.3,
                1.2,
                61.0,
                new List<List<(Double X, Double Y)>>());
        }
    }
}

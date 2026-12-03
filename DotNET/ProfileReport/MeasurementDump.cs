using System.Globalization;
using System.Text;

using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// Writes the blade-up gaps, curve samples, and leaving connectors for one run.
    /// The haul list is not changed. This is the evidence for the measurement.
    /// </summary>
    internal static class MeasurementDump
    {
        /// <summary>
        /// Writes <c>measurement.txt</c> beside the trace.
        /// A run with no lifecycle writes an empty explanation.
        /// </summary>
        /// <param name="Result">Finished run.</param>
        /// <param name="OutDir">Directory that already holds the trace.</param>
        internal static void Write
            (
            HaulBuilderResult? Result,
            String OutDir
            )
        {
            StringBuilder Text = new StringBuilder();
            if ((Result == null) || (Result.LifecycleGuidance == null))
            {
                Text.AppendLine("No lifecycle.");
            }
            else
            {
                WriteBladeUp(Text, Result.LifecycleGuidance.Segments);
                WriteGapClasses(Text, Result);
                WriteCurves(Text, Result);
                WriteLeaving(Text, Result);
            }

            File.WriteAllText(Path.Combine(OutDir, "measurement.txt"), Text.ToString());
        }

        /// <summary>
        /// Lists every driven gap between consecutive cuts, then the worst hauls.
        /// A gap is the blade-up path from the end of one cut to the start of the next.
        /// </summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Segments">Lifecycle in drive order.</param>
        private static void WriteBladeUp
            (
            StringBuilder Text,
            IReadOnlyList<LifecyclePlanner.Segment>? Segments
            )
        {
            Text.AppendLine("Blade-up gaps");
            if ((Segments == null) || (Segments.Count == 0))
            {
                Text.AppendLine("none");
                return;
            }

            Dictionary<Int32, List<LifecyclePlanner.Segment>> ByRoute =
                new Dictionary<Int32, List<LifecyclePlanner.Segment>>();
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (Segment == null)
                {
                    continue;
                }

                if (!ByRoute.TryGetValue(Segment.RouteNumber, out List<LifecyclePlanner.Segment>? Group)
                    || (Group == null))
                {
                    Group = new List<LifecyclePlanner.Segment>();
                    ByRoute.Add(Segment.RouteNumber, Group);
                }

                Group.Add(Segment);
            }

            List<Gap> Gaps = new List<Gap>();
            foreach (KeyValuePair<Int32, List<LifecyclePlanner.Segment>> Entry in ByRoute)
            {
                Gaps.AddRange(GapsOf(Entry.Key, Entry.Value));
            }

            Gaps.Sort((Left, Right) => Right.Metres.CompareTo(Left.Metres));
            Double Total = 0.0;
            Double Longest = 0.0;
            Dictionary<Int32, Double> SumByRoute = new Dictionary<Int32, Double>();
            foreach (Gap Gap in Gaps)
            {
                Total += Gap.Metres;
                if (Gap.Metres > Longest)
                {
                    Longest = Gap.Metres;
                }

                Double Have = 0.0;
                SumByRoute.TryGetValue(Gap.Route, out Have);
                SumByRoute[Gap.Route] = Have + Gap.Metres;
            }

            Double LongestHaul = 0.0;
            Int32 LongestRoute = 0;
            foreach (KeyValuePair<Int32, Double> Entry in SumByRoute)
            {
                if (Entry.Value > LongestHaul)
                {
                    LongestHaul = Entry.Value;
                    LongestRoute = Entry.Key;
                }
            }

            Text.AppendLine("gap_count=" + Gaps.Count.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("total_m=" + Total.ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("longest_single_gap_m=" + Longest.ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("longest_haul_sum_m=" + LongestHaul.ToString("0.000", CultureInfo.InvariantCulture)
                + " route=" + LongestRoute.ToString(CultureInfo.InvariantCulture));
            Int32 Over = 0;
            foreach (Gap Gap in Gaps)
            {
                if (Gap.Metres > 30.0)
                {
                    Over += 1;
                }
            }

            Text.AppendLine("gaps_over_30m=" + Over.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("longest 12 gaps:");
            Int32 Shown = Math.Min(12, Gaps.Count);
            for (Int32 Index = 0; Index < Shown; Index += 1)
            {
                Gap Gap = Gaps[Index];
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "  route {0} {1:F2} m straight {2:F2} m phases {3} from ({4:F1},{5:F1}) to ({6:F1},{7:F1})",
                    Gap.Route,
                    Gap.Metres,
                    Gap.StraightM,
                    Gap.Phases,
                    Gap.FromX,
                    Gap.FromY,
                    Gap.ToX,
                    Gap.ToY));
            }

            List<KeyValuePair<Int32, Double>> Hauls = new List<KeyValuePair<Int32, Double>>(SumByRoute);
            Hauls.Sort((Left, Right) => Right.Value.CompareTo(Left.Value));
            Text.AppendLine("longest haul sums:");
            Shown = Math.Min(8, Hauls.Count);
            for (Int32 Index = 0; Index < Shown; Index += 1)
            {
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "  route {0} sum {1:F2} m",
                    Hauls[Index].Key,
                    Hauls[Index].Value));
            }
        }

        /// <summary>
        /// Labels each published gap inter-piece or intra-piece and compares the planner's price
        /// with the length the lifecycle drove. A note that does not land on a gap is counted unmatched.
        /// </summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Result">Finished run. The route still carries the notes.</param>
        private static void WriteGapClasses
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine("Gap classes");
            List<Pass.CutGapNote> Notes = new List<Pass.CutGapNote>();
            Int32 MarkedHauls = 0;
            if ((Result.Route != null) && (Result.Route.OrderedPasses != null))
            {
                foreach (Pass Pass in Result.Route.OrderedPasses)
                {
                    if ((Pass.CutPieceEnds != null) && (Pass.CutPieceEnds.Count > 0))
                    {
                        MarkedHauls += 1;
                    }

                    if (Pass.CutGapNotes == null)
                    {
                        continue;
                    }

                    Notes.AddRange(Pass.CutGapNotes);
                }
            }

            List<Gap> Gaps = new List<Gap>();
            if (Result.LifecycleGuidance?.Segments != null)
            {
                Dictionary<Int32, List<LifecyclePlanner.Segment>> ByRoute =
                    new Dictionary<Int32, List<LifecyclePlanner.Segment>>();
                foreach (LifecyclePlanner.Segment Segment in Result.LifecycleGuidance.Segments)
                {
                    if (Segment == null)
                    {
                        continue;
                    }

                    if (!ByRoute.TryGetValue(Segment.RouteNumber, out List<LifecyclePlanner.Segment>? Group)
                        || (Group == null))
                    {
                        Group = new List<LifecyclePlanner.Segment>();
                        ByRoute.Add(Segment.RouteNumber, Group);
                    }

                    Group.Add(Segment);
                }

                foreach (KeyValuePair<Int32, List<LifecyclePlanner.Segment>> Entry in ByRoute)
                {
                    Gaps.AddRange(GapsOf(Entry.Key, Entry.Value));
                }
            }

            Boolean[] Used = new Boolean[Notes.Count];
            Int32 Inter = 0;
            Int32 Intra = 0;
            Int32 UnmarkedKind = 0;
            Int32 Unmatched = 0;
            Text.AppendLine("marked_hauls=" + MarkedHauls.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("notes=" + Notes.Count.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("published_gaps=" + Gaps.Count.ToString(CultureInfo.InvariantCulture));
            Double CapM = (Result.Options != null) ? Result.Options.MaxBladeUpTransitM : 0.0;
            Double OverLimitM = CapM * 1.05;
            List<String> FoldLines = new List<String>();
            Dictionary<String, (Int32 Count, Double Bcy)> FoldByStep =
                new Dictionary<String, (Int32 Count, Double Bcy)>();
            foreach (Gap Gap in Gaps)
            {
                Int32 Found = -1;
                Double Best = 8.0;
                for (Int32 Index = 0; Index < Notes.Count; Index += 1)
                {
                    if (Used[Index])
                    {
                        continue;
                    }

                    Pass.CutGapNote Note = Notes[Index];
                    Double From = Math.Abs(Note.FromX - Gap.FromX) + Math.Abs(Note.FromY - Gap.FromY);
                    Double To = Math.Abs(Note.ToX - Gap.ToX) + Math.Abs(Note.ToY - Gap.ToY);
                    Double Score = From + To;
                    if (Score < Best)
                    {
                        Best = Score;
                        Found = Index;
                    }
                }

                if (Found < 0)
                {
                    Unmatched += 1;
                    Text.AppendLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "  route {0} unmatched driven {1:F2} m straight {2:F2} m phases {3}",
                        Gap.Route,
                        Gap.Metres,
                        Gap.StraightM,
                        Gap.Phases));
                    if ((CapM > 0.0) && (Gap.Metres > OverLimitM))
                    {
                        NoteFold(FoldLines, FoldByStep, Gap.Route, "unmatched", "not-recorded", Gap.Metres, 0.0);
                    }

                    continue;
                }

                Used[Found] = true;
                Pass.CutGapNote Matched = Notes[Found];
                String Kind = Matched.PieceEnds <= 0
                    ? "unmarked"
                    : (Matched.InterPiece ? "inter" : "intra");
                if (Matched.PieceEnds <= 0)
                {
                    UnmarkedKind += 1;
                }
                else if (Matched.InterPiece)
                {
                    Inter += 1;
                }
                else
                {
                    Intra += 1;
                }

                Double Delta = Gap.Metres - Matched.PricedM;
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "  route {0} {1} pieces {2} driven {3:F2} m priced {4:F2} m delta {5:F2} m straight {6:F2} m phases {7} from ({8:F1},{9:F1})",
                    Gap.Route,
                    Kind,
                    Matched.PieceEnds,
                    Gap.Metres,
                    Matched.PricedM,
                    Delta,
                    Gap.StraightM,
                    Gap.Phases,
                    Gap.FromX,
                    Gap.FromY));
                if ((CapM > 0.0) && (Gap.Metres > OverLimitM))
                {
                    String Showed = Matched.PlanRecorded
                        ? (Matched.PlanShowedRun ? "yes" : "no")
                        : "not-recorded";
                    String Step = String.IsNullOrEmpty(Matched.AssemblyStep)
                        ? "unspecified"
                        : Matched.AssemblyStep;
                    NoteFold(FoldLines, FoldByStep, Gap.Route, Step, Showed, Gap.Metres, Matched.LaterRunBcy);
                }
            }

            Text.AppendLine("inter=" + Inter.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("intra=" + Intra.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("unmarked=" + UnmarkedKind.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("unmatched=" + Unmatched.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("Missed folds");
            Text.AppendLine("cap_m=" + CapM.ToString("0.###", CultureInfo.InvariantCulture));
            Text.AppendLine("over=" + FoldLines.Count.ToString(CultureInfo.InvariantCulture));
            foreach (String Line in FoldLines)
            {
                Text.AppendLine(Line);
            }

            foreach (KeyValuePair<String, (Int32 Count, Double Bcy)> Entry in FoldByStep)
            {
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "  step {0} count {1} later_bcy {2:F3}",
                    Entry.Key,
                    Entry.Value.Count,
                    Entry.Value.Bcy));
            }
        }

        /// <summary>
        /// Records one published hop that is still longer than the cap, and adds it to the step tally.
        /// </summary>
        /// <param name="Lines">One line per hop, in the order the gaps were matched.</param>
        /// <param name="ByStep">Count and later-run bank cubic yards for each planner step.</param>
        /// <param name="Route">Route number of the hop.</param>
        /// <param name="Step">Planner step that wrote the cut cells.</param>
        /// <param name="Showed">Whether the coverage plan of those cells had the later run.</param>
        /// <param name="HopM">Driven length of the hop, in metres.</param>
        /// <param name="LaterBcy">Bank cubic yards of the later run.</param>
        private static void NoteFold
            (
            List<String> Lines,
            Dictionary<String, (Int32 Count, Double Bcy)> ByStep,
            Int32 Route,
            String Step,
            String Showed,
            Double HopM,
            Double LaterBcy
            )
        {
            Lines.Add(String.Format(
                CultureInfo.InvariantCulture,
                "  route {0} step {1} showed {2} hop {3:F2} m later_bcy {4:F3}",
                Route,
                Step,
                Showed,
                HopM,
                LaterBcy));
            (Int32 Count, Double Bcy) Have = (0, 0.0);
            ByStep.TryGetValue(Step, out Have);
            ByStep[Step] = (Have.Count + 1, Have.Bcy + LaterBcy);
        }

        /// <summary>
        /// Counts tight bends with the same window the drivability check uses.
        /// One bend is a run of consecutive windows, not each sample.
        /// </summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Result">Finished run.</param>
        private static void WriteCurves
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine("Curves");
            if (Result.LifecycleGuidance == null)
            {
                Text.AppendLine("none");
                return;
            }

            Double DiameterFt = (Result.Options != null) && (Result.Options.MinimumTurningDiameterFt > 0.0)
                ? Result.Options.MinimumTurningDiameterFt
                : Constants.DEFAULT_TURNING_CIRCLE_FT;
            Double RadiusM = DiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            DrivabilityCheck.CurveInspection Found =
                DrivabilityCheck.Inspect(Result.LifecycleGuidance, RadiusM);
            Text.AppendLine("count=" + Found.Issues.Count.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("min_radius_m=" + Found.MinimumRadiusM.ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("window_m=" + RadiusM.ToString("0.000", CultureInfo.InvariantCulture));
            Dictionary<String, Int32> ByLeg = new Dictionary<String, Int32>();
            Int32 Joins = 0;
            foreach (DrivabilityCheck.TightBend Bend in Found.Bends)
            {
                String Leg = Bend.IsJoin
                    ? "join " + Bend.PreviousPhase.ToString() + "->" + Bend.Phase.ToString()
                    : LegName(Bend.Phase);
                Int32 Have = 0;
                ByLeg.TryGetValue(Leg, out Have);
                ByLeg[Leg] = Have + 1;
                if (Bend.IsJoin)
                {
                    Joins += 1;
                }
            }

            Text.AppendLine("joins=" + Joins.ToString(CultureInfo.InvariantCulture));
            List<KeyValuePair<String, Int32>> Legs = new List<KeyValuePair<String, Int32>>(ByLeg);
            Legs.Sort((Left, Right) => Right.Value.CompareTo(Left.Value));
            foreach (KeyValuePair<String, Int32> Entry in Legs)
            {
                Text.AppendLine("  " + Entry.Key + " " + Entry.Value.ToString(CultureInfo.InvariantCulture));
            }

            List<DrivabilityCheck.TightBend> Worst = new List<DrivabilityCheck.TightBend>();
            foreach (DrivabilityCheck.TightBend Bend in Found.Bends)
            {
                if (!Bend.IsJoin)
                {
                    Worst.Add(Bend);
                }
            }

            Worst.Sort((Left, Right) => Left.RadiusM.CompareTo(Right.RadiusM));
            Text.AppendLine("worst windows, tightest first, up to 15:");
            Int32 Shown = Math.Min(15, Worst.Count);
            for (Int32 Index = 0; Index < Shown; Index += 1)
            {
                DrivabilityCheck.TightBend Bend = Worst[Index];
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "  route {0} {1} radius {2:F3} m turn {3:F1} deg at ({4:F1},{5:F1})",
                    Bend.RouteNumber,
                    Bend.Phase,
                    Bend.RadiusM,
                    Bend.TurnRad * 180.0 / Math.PI,
                    Bend.X,
                    Bend.Y));
            }
        }

        /// <summary>
        /// The leg name the report uses for a phase.
        /// Lineup, exit, and grade stay distinct from the blade-down work.
        /// </summary>
        /// <param name="Phase">Lifecycle phase.</param>
        /// <returns>lineup, cut, transit, fill, grade, exit, or the phase name.</returns>
        private static String LegName
            (
            LifecyclePlanner.Phase Phase
            )
        {
            if ((Phase == LifecyclePlanner.Phase.LineupCut)
                || (Phase == LifecyclePlanner.Phase.LineupFill)
                || (Phase == LifecyclePlanner.Phase.LineupGrade))
            {
                return "lineup";
            }

            if (Phase == LifecyclePlanner.Phase.Cut)
            {
                return "cut";
            }

            if ((Phase == LifecyclePlanner.Phase.Transit)
                || (Phase == LifecyclePlanner.Phase.TransitToNextCut))
            {
                return "transit";
            }

            if (Phase == LifecyclePlanner.Phase.Fill)
            {
                return "fill";
            }

            if ((Phase == LifecyclePlanner.Phase.Grade)
                || (Phase == LifecyclePlanner.Phase.TurnToGrade))
            {
                return "grade";
            }

            if ((Phase == LifecyclePlanner.Phase.ExitCut)
                || (Phase == LifecyclePlanner.Phase.ExitFill)
                || (Phase == LifecyclePlanner.Phase.ExitGrade))
            {
                return "exit";
            }

            return Phase.ToString();
        }

        /// <summary>
        /// Counts connector centrelines that leave the mask, including ones the join repair did not rebuild.
        /// </summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Result">Finished run.</param>
        private static void WriteLeaving
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            Text.AppendLine("Leaving");
            if (Result.LeaveField != null)
            {
                Text.AppendLine("reported: " + Result.LeaveField.Format());
            }

            Grid? Field = Result.Grid;
            IReadOnlyList<LifecyclePlanner.Segment>? Segments = Result.LifecycleGuidance?.Segments;
            if ((Field == null) || (Segments == null))
            {
                Text.AppendLine("no grid");
                return;
            }

            Int32 Connectors = 0;
            Int32 Leaving = 0;
            Double Outside = 0.0;
            Dictionary<String, Int32> ByPhase = new Dictionary<String, Int32>();
            List<String> Samples = new List<String>();
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (!IsConnector(Segment.Phase) || (Segment.Points == null) || (Segment.Points.Count < 2))
                {
                    continue;
                }

                Connectors += 1;
                Double Metres = 0.0;
                Boolean Any = false;
                (Double X, Double Y) Far = Segment.Points[0];
                Double FarM = 0.0;
                for (Int32 Index = 0; Index < Segment.Points.Count; Index += 1)
                {
                    (Double X, Double Y) Point = Segment.Points[Index];
                    if (Field.ContainsWorldXy(Point.X, Point.Y))
                    {
                        continue;
                    }

                    Any = true;
                    Double DistanceM = Field.MetresOutside(Point.X, Point.Y, out String Side);
                    if (DistanceM > FarM)
                    {
                        FarM = DistanceM;
                        Far = Point;
                    }
                }

                if (!Any)
                {
                    continue;
                }

                for (Int32 Index = 1; Index < Segment.Points.Count; Index += 1)
                {
                    (Double X, Double Y) From = Segment.Points[Index - 1];
                    (Double X, Double Y) To = Segment.Points[Index];
                    Boolean FromOut = !Field.ContainsWorldXy(From.X, From.Y);
                    Boolean ToOut = !Field.ContainsWorldXy(To.X, To.Y);
                    if (!FromOut && !ToOut)
                    {
                        continue;
                    }

                    Double Length = Distance(From, To);
                    Metres += (FromOut && ToOut) ? Length : Length * 0.5;
                }

                Leaving += 1;
                Outside += Metres;
                String Key = Segment.Phase.ToString();
                Int32 Have = 0;
                ByPhase.TryGetValue(Key, out Have);
                ByPhase[Key] = Have + 1;
                if (Samples.Count < 8)
                {
                    Samples.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "  route {0} {1} outside {2:F1} m farthest {3:F2} m at ({4:F1},{5:F1})",
                        Segment.RouteNumber,
                        Segment.Phase,
                        Metres,
                        FarM,
                        Far.X,
                        Far.Y));
                }
            }

            Text.AppendLine("connector_segments=" + Connectors.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("leaving_connectors=" + Leaving.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("outside_m=" + Outside.ToString("0.0", CultureInfo.InvariantCulture));
            foreach (KeyValuePair<String, Int32> Entry in ByPhase)
            {
                Text.AppendLine("  " + Entry.Key + " " + Entry.Value.ToString(CultureInfo.InvariantCulture));
            }

            foreach (String Sample in Samples)
            {
                Text.AppendLine(Sample);
            }
        }

        /// <summary>True for a blade-up connector the guidance drives between work.</summary>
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

        /// <summary>One driven hop between two cuts of the same haul.</summary>
        private readonly struct Gap
        {
            /// <summary>Initializes the hop.</summary>
            /// <param name="Route">One-based haul.</param>
            /// <param name="Metres">Driven length.</param>
            /// <param name="StraightM">Straight line from the first point to the last.</param>
            /// <param name="Phases">Phase names in drive order.</param>
            /// <param name="FromX">Easting of the first point.</param>
            /// <param name="FromY">Northing of the first point.</param>
            /// <param name="ToX">Easting of the last point.</param>
            /// <param name="ToY">Northing of the last point.</param>
            public Gap
                (
                Int32 Route,
                Double Metres,
                Double StraightM,
                String Phases,
                Double FromX,
                Double FromY,
                Double ToX,
                Double ToY
                )
            {
                this.Route = Route;
                this.Metres = Metres;
                this.StraightM = StraightM;
                this.Phases = Phases;
                this.FromX = FromX;
                this.FromY = FromY;
                this.ToX = ToX;
                this.ToY = ToY;
            }

            /// <summary>Gets the haul.</summary>
            public Int32 Route { get; }

            /// <summary>Gets the driven length in metres.</summary>
            public Double Metres { get; }

            /// <summary>Gets the straight-line length in metres.</summary>
            public Double StraightM { get; }

            /// <summary>Gets the phase names.</summary>
            public String Phases { get; }

            /// <summary>Gets the start easting.</summary>
            public Double FromX { get; }

            /// <summary>Gets the start northing.</summary>
            public Double FromY { get; }

            /// <summary>Gets the end easting.</summary>
            public Double ToX { get; }

            /// <summary>Gets the end northing.</summary>
            public Double ToY { get; }
        }

        /// <summary>
        /// Driven blade-up hops between cuts of one haul.
        /// The haul to the fill is not a hop.
        /// </summary>
        /// <param name="Route">One-based haul.</param>
        /// <param name="Segments">That haul, in drive order.</param>
        /// <returns>The hops.</returns>
        private static List<Gap> GapsOf
            (
            Int32 Route,
            List<LifecyclePlanner.Segment> Segments
            )
        {
            List<Gap> Gaps = new List<Gap>();
            List<LifecyclePlanner.Segment> Pending = new List<LifecyclePlanner.Segment>();
            Boolean AfterCut = false;
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (Segment.Phase == LifecyclePlanner.Phase.Cut)
                {
                    if (AfterCut && (Pending.Count > 0))
                    {
                        Gaps.Add(MakeGap(Route, Pending));
                    }

                    Pending.Clear();
                    AfterCut = true;
                    continue;
                }

                if (AfterCut && !Segment.BladeDown)
                {
                    Pending.Add(Segment);
                }
                else if (Segment.BladeDown)
                {
                    Pending.Clear();
                    AfterCut = false;
                }
            }

            return Gaps;
        }

        /// <summary>Builds one hop from the blade-up segments between two cuts.</summary>
        /// <param name="Route">One-based haul.</param>
        /// <param name="Pending">Segments in drive order.</param>
        /// <returns>The hop.</returns>
        private static Gap MakeGap
            (
            Int32 Route,
            List<LifecyclePlanner.Segment> Pending
            )
        {
            Double Metres = 0.0;
            List<String> Names = new List<String>();
            (Double X, Double Y) From = (0.0, 0.0);
            (Double X, Double Y) To = (0.0, 0.0);
            Boolean Have = false;
            foreach (LifecyclePlanner.Segment Segment in Pending)
            {
                Double PhaseM = 0.0;
                if ((Segment.Points != null) && (Segment.Points.Count >= 2))
                {
                    for (Int32 Index = 1; Index < Segment.Points.Count; Index += 1)
                    {
                        PhaseM += Distance(Segment.Points[Index - 1], Segment.Points[Index]);
                    }
                }

                Names.Add(Segment.Phase.ToString() + ":" + PhaseM.ToString("0.0", CultureInfo.InvariantCulture));
                if ((Segment.Points == null) || (Segment.Points.Count == 0))
                {
                    continue;
                }

                if (!Have)
                {
                    From = Segment.Points[0];
                    Have = true;
                }

                To = Segment.Points[Segment.Points.Count - 1];
                for (Int32 Index = 1; Index < Segment.Points.Count; Index += 1)
                {
                    Metres += Distance(Segment.Points[Index - 1], Segment.Points[Index]);
                }
            }

            String Phases = String.Join("+", Names);
            return new Gap(Route, Metres, Distance(From, To), Phases, From.X, From.Y, To.X, To.Y);
        }

        /// <summary>Distance between two points.</summary>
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

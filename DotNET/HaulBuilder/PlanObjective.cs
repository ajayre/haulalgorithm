using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Plan objective: machine hours plus a complexity charge. The charge is
    /// zero unless a caller sets the three penalties, so today's plans stay put.
    /// Packing and a second leftover sweep are kept only when that choice
    /// lowers the objective. An outside connector and a run direction pay the
    /// outside penalty on top of their length, so a zero penalty still picks
    /// the shortest path. Drivability stays a hard reject and is not priced here.
    /// </summary>
    public static class PlanObjective
    {
        /// <summary>
        /// One field's objective, with the counts the complexity charge is built from.
        /// </summary>
        public sealed class Report
        {
            /// <summary>Deterministic scraper hours, from the guidance clock.</summary>
            public Double MachineHours { get; internal set; }

            /// <summary>Penalty seconds turned into hours. Zero when every penalty is zero.</summary>
            public Double ComplexityHours { get; internal set; }

            /// <summary>Machine hours plus complexity hours.</summary>
            public Double ObjectiveHours { get; internal set; }

            /// <summary>Scraper routes. Finishing passes are not included.</summary>
            public Int32 Routes { get; internal set; }

            /// <summary>Mean scraper load as a fraction of the bowl.</summary>
            public Double MeanLoad { get; internal set; }

            /// <summary>Largest bulk-route connector length divided by its cut, fill, and grade.</summary>
            public Double WorstConnectorRatio { get; internal set; }

            /// <summary>Route number of <see cref="WorstConnectorRatio"/>. Zero when there is no bulk route.</summary>
            public Int32 WorstConnectorRoute { get; internal set; }

            /// <summary>Bank cubic yards handed to finishing.</summary>
            public Double FinishingBcy { get; internal set; }

            /// <summary>Deepest finishing cell, in millimetres.</summary>
            public Double FinishingMaxDepthMm { get; internal set; }

            /// <summary>Curvature and heading-jump failures. These are not priced.</summary>
            public Int32 DrivabilityFailures { get; internal set; }

            /// <summary>Turns beyond cut, carry, spread, turnaround, and grade return.</summary>
            public Int32 ExtraTurns { get; internal set; }

            /// <summary>Cut and spread runs beyond one of each, summed over scraper trips.</summary>
            public Int32 ExtraRuns { get; internal set; }

            /// <summary>Connectors with a point outside the field mask.</summary>
            public Int32 OutsideConnectors { get; internal set; }
        }

        /// <summary>
        /// Seconds of complexity for one choice or one finished plan.
        /// Negative penalties are treated as zero.
        /// </summary>
        /// <param name="ExtraTurns">Turns beyond the canonical cycle.</param>
        /// <param name="ExtraRuns">Runs beyond one cut and one spread.</param>
        /// <param name="OutsideConnectors">Connectors that leave the field.</param>
        /// <param name="TurnPenaltyS">Seconds per extra turn.</param>
        /// <param name="RunPenaltyS">Seconds per extra run.</param>
        /// <param name="OutsidePenaltyS">Seconds per outside connector.</param>
        /// <returns>Complexity in seconds.</returns>
        public static Double ComplexitySeconds
            (
            Int32 ExtraTurns,
            Int32 ExtraRuns,
            Int32 OutsideConnectors,
            Double TurnPenaltyS,
            Double RunPenaltyS,
            Double OutsidePenaltyS
            )
        {
            Double Turns = Math.Max(0, ExtraTurns) * Math.Max(0.0, TurnPenaltyS);
            Double Runs = Math.Max(0, ExtraRuns) * Math.Max(0.0, RunPenaltyS);
            Double Outside = Math.Max(0, OutsideConnectors) * Math.Max(0.0, OutsidePenaltyS);
            return Turns + Runs + Outside;
        }

        /// <summary>
        /// Scores a finished plan. Machine hours are the deterministic guidance
        /// clock. Complexity hours use the penalties passed in, which are the
        /// values the run was built with.
        /// </summary>
        /// <param name="Result">Completed plan. A null result scores as zeros.</param>
        /// <param name="TurnPenaltyS">Seconds per extra turn used for this plan.</param>
        /// <param name="RunPenaltyS">Seconds per extra run used for this plan.</param>
        /// <param name="OutsidePenaltyS">Seconds per outside connector used for this plan.</param>
        /// <returns>The table row for this field.</returns>
        public static Report Measure
            (
            HaulBuilderResult Result,
            Double TurnPenaltyS,
            Double RunPenaltyS,
            Double OutsidePenaltyS
            )
        {
            Report Row = new Report();
            if (Result == null)
            {
                return Row;
            }

            Row.MachineHours = Result.Metrics == null ? 0.0 : Result.Metrics.DeterministicHours;
            Row.FinishingBcy = Result.FinishingHandedBcy;
            Row.FinishingMaxDepthMm = Result.FinishingMaxDepthM * 1000.0;
            Row.DrivabilityFailures = Result.DrivabilityIssues == null
                ? 0
                : Result.DrivabilityIssues.Count;
            List<Pass> Passes = Result.Route == null ? null : Result.Route.OrderedPasses;
            if (Passes != null)
            {
                Double Load = 0.0;
                foreach (Pass Pass in Passes)
                {
                    if ((Pass == null) || Pass.Finishing)
                    {
                        continue;
                    }

                    Row.Routes += 1;
                    Load += Pass.LoadBcy;
                }

                Double Bowl = BowlBcy(Result.Options);
                Row.MeanLoad = (Row.Routes == 0) || !(Bowl > 0.0) ? 0.0 : (Load / Row.Routes) / Bowl;
            }

            CountStructure(Result, Passes, out Int32 ExtraTurns, out Int32 ExtraRuns, out Int32 Outside);
            Row.ExtraTurns = ExtraTurns;
            Row.ExtraRuns = ExtraRuns;
            Row.OutsideConnectors = Outside;
            Double ComplexityS = ComplexitySeconds(
                ExtraTurns,
                ExtraRuns,
                Outside,
                TurnPenaltyS,
                RunPenaltyS,
                OutsidePenaltyS);
            Row.ComplexityHours = ComplexityS / 3600.0;
            Row.ObjectiveHours = Row.MachineHours + Row.ComplexityHours;
            (Int32 Route, Double Ratio) Worst = WorstBulkConnector(Result, Passes);
            Row.WorstConnectorRoute = Worst.Route;
            Row.WorstConnectorRatio = Worst.Ratio;
            return Row;
        }

        /// <summary>
        /// Complexity seconds using the penalties of the haul run now executing.
        /// Zero when the run did not set a scope.
        /// </summary>
        /// <param name="ExtraTurns">Turns beyond the canonical cycle.</param>
        /// <param name="ExtraRuns">Runs beyond one cut and one spread.</param>
        /// <param name="OutsideConnectors">Connectors that leave the field.</param>
        /// <returns>Complexity in seconds.</returns>
        internal static Double PenaltySeconds
            (
            Int32 ExtraTurns,
            Int32 ExtraRuns,
            Int32 OutsideConnectors
            )
        {
            return ComplexitySeconds(
                ExtraTurns,
                ExtraRuns,
                OutsideConnectors,
                SmallLoadRules.TurnPenaltyS,
                SmallLoadRules.RunPenaltyS,
                SmallLoadRules.OutsidePenaltyS);
        }

        /// <summary>
        /// True when packing a fragment still lowers the objective. The fragment
        /// adds one run and the turn onto it. A zero penalty is the old test:
        /// extra drive time strictly under the solo-trip allowance.
        /// </summary>
        /// <param name="ExtraS">Extra seconds of driving to include the fragment.</param>
        /// <param name="AllowanceS">Seconds the solo trip may spend, scaled by the fragment's share of the bowl.</param>
        /// <returns>True when the fragment belongs on this trip.</returns>
        internal static Boolean PackingPays
            (
            Double ExtraS,
            Double AllowanceS
            )
        {
            return (ExtraS + PenaltySeconds(1, 1, 0)) < AllowanceS;
        }

        /// <summary>
        /// True when a second leftover heading still lowers the objective.
        /// The first heading is the leftover trip and is always kept. Another
        /// heading is an extra sweep. A zero penalty keeps it, which is today's
        /// second sweep. A positive penalty keeps it only when a separate
        /// return across the field costs more than the charge.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <returns>True when the next heading should be swept.</returns>
        internal static Boolean ExtraSweepLinePays
            (
            Grid Grid
            )
        {
            Double PenaltyS = PenaltySeconds(1, 1, 0);
            if (!(PenaltyS > 0.0))
            {
                return true;
            }

            if (Grid == null)
            {
                return false;
            }

            return AvoidedReturnSeconds(Grid, SmallLoadRules.TurningRadiusM) > PenaltyS;
        }

        /// <summary>
        /// Metres to add to a connector's length when it leaves the field.
        /// Zero when the path stays in, or when the outside penalty is zero,
        /// so the shortest path still wins.
        /// </summary>
        /// <param name="LeavesField">True when a sample of the connector is outside the mask.</param>
        /// <returns>Penalty converted at turn speed, in metres.</returns>
        internal static Double OutsidePenaltyMetres
            (
            Boolean LeavesField
            )
        {
            if (!LeavesField)
            {
                return 0.0;
            }

            Double PenaltyS = SmallLoadRules.OutsidePenaltyS;
            if (!(PenaltyS > 0.0))
            {
                return 0.0;
            }

            return PenaltyS * Math.Max(SmallLoadRules.TurnSpeedMps, 0.1);
        }

        /// <summary>
        /// Seconds a separate return would cost: a U-turn, a trip across the
        /// field, and the two lineups. Lane changes scale this by the bowl
        /// still empty.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="MinimumRadiusM">Radius of the U-turn, in metres.</param>
        /// <returns>Seconds.</returns>
        private static Double AvoidedReturnSeconds
            (
            Grid Grid,
            Double MinimumRadiusM
            )
        {
            Double TurnSpeed = Math.Max(SmallLoadRules.TurnSpeedMps, 0.1);
            Double ReturnSpeed = Math.Max(SmallLoadRules.ReturnSpeedMps, 0.1);
            Double Radius = Math.Max(MinimumRadiusM, Grid.GridSizeM);
            Double SpanM = Math.Max(Grid.Width, Grid.Height) * Grid.GridSizeM;
            Double LineupM = SmallLoadRules.EquipmentLengthM;
            return (Math.PI * Radius / TurnSpeed)
                + (SpanM / ReturnSpeed)
                + ((2.0 * LineupM) / TurnSpeed);
        }

        /// <summary>Bowl capacity in bank cubic yards. Zero when the options are missing.</summary>
        /// <param name="Options">Run options.</param>
        /// <returns>Bank cubic yards.</returns>
        private static Double BowlBcy
            (
            HaulBuilderOptions Options
            )
        {
            if ((Options == null) || !(Options.ScraperCapacityLcy > 0.0))
            {
                return 0.0;
            }

            Double Swell = Options.SwellFactor > 0.0 ? Options.SwellFactor : 1.0;
            return Options.ScraperCapacityLcy / Swell;
        }

        /// <summary>
        /// Counts extra turns, extra runs, and outside connectors on scraper routes.
        /// </summary>
        /// <param name="Result">Completed plan.</param>
        /// <param name="Passes">Routes in drive order. Null counts nothing.</param>
        /// <param name="ExtraTurns">Turns beyond the canonical cycle.</param>
        /// <param name="ExtraRuns">Runs beyond one cut and one spread.</param>
        /// <param name="OutsideConnectors">Connectors that leave the field.</param>
        private static void CountStructure
            (
            HaulBuilderResult Result,
            List<Pass> Passes,
            out Int32 ExtraTurns,
            out Int32 ExtraRuns,
            out Int32 OutsideConnectors
            )
        {
            ExtraTurns = 0;
            ExtraRuns = 0;
            OutsideConnectors = 0;
            if ((Passes == null)
                || (Result.LifecycleGuidance == null)
                || (Result.LifecycleGuidance.Segments == null))
            {
                return;
            }

            Dictionary<Int32, List<LifecyclePlanner.Segment>> ByRoute =
                new Dictionary<Int32, List<LifecyclePlanner.Segment>>();
            foreach (LifecyclePlanner.Segment Segment in Result.LifecycleGuidance.Segments)
            {
                if ((Segment == null) || (Segment.RouteNumber <= 0))
                {
                    continue;
                }

                if (!ByRoute.TryGetValue(Segment.RouteNumber, out List<LifecyclePlanner.Segment> Group))
                {
                    Group = new List<LifecyclePlanner.Segment>();
                    ByRoute[Segment.RouteNumber] = Group;
                }

                Group.Add(Segment);
            }

            Grid Grid = Result.Grid;
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                Int32 RouteNumber = Index + 1;
                if (!ByRoute.TryGetValue(RouteNumber, out List<LifecyclePlanner.Segment> Segments))
                {
                    continue;
                }

                CountRoute(Segments, Grid, ref ExtraTurns, ref ExtraRuns, ref OutsideConnectors);
            }
        }

        /// <summary>
        /// Adds one trip's extras. The carry into the spread, the turnaround,
        /// and the grade-return retrace are the canonical cycle and are not charged.
        /// A transit between cut runs, or between spread runs, is an extra turn.
        /// </summary>
        /// <param name="Segments">This route's segments, in drive order.</param>
        /// <param name="Grid">Field mask. Null does not mark any connector as outside.</param>
        /// <param name="ExtraTurns">Running extra-turn count.</param>
        /// <param name="ExtraRuns">Running extra-run count.</param>
        /// <param name="OutsideConnectors">Running outside-connector count.</param>
        private static void CountRoute
            (
            List<LifecyclePlanner.Segment> Segments,
            Grid Grid,
            ref Int32 ExtraTurns,
            ref Int32 ExtraRuns,
            ref Int32 OutsideConnectors
            )
        {
            Int32 CutRuns = 0;
            Int32 FillRuns = 0;
            Int32 TransitsBeforeFill = 0;
            Int32 TransitsBetweenFills = 0;
            Int32 GradeTurns = 0;
            Boolean SeenFill = false;
            Boolean SeenGradeTurn = false;
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (IsConnector(Segment.Phase) && LeavesField(Segment, Grid))
                {
                    OutsideConnectors += 1;
                }

                switch (Segment.Phase)
                {
                    case LifecyclePlanner.Phase.Cut:
                        CutRuns += 1;
                        break;
                    case LifecyclePlanner.Phase.Fill:
                        FillRuns += 1;
                        SeenFill = true;
                        break;
                    case LifecyclePlanner.Phase.TurnToGrade:
                        GradeTurns += 1;
                        SeenGradeTurn = true;
                        break;
                    case LifecyclePlanner.Phase.ManualAssist:
                        ExtraTurns += 1;
                        break;
                    case LifecyclePlanner.Phase.Transit:
                        if (SeenGradeTurn)
                        {
                            // Grade return retraces the fill connectors. That is the
                            // allowed grade-return, not another turn.
                            break;
                        }

                        if (!SeenFill)
                        {
                            TransitsBeforeFill += 1;
                        }
                        else
                        {
                            TransitsBetweenFills += 1;
                        }

                        break;
                }
            }

            ExtraRuns += Math.Max(0, CutRuns - 1) + Math.Max(0, FillRuns - 1);
            // One transit from the cuts to the spread is the carry. With no spread
            // there is no carry to forgive, so every inter-cut transit is extra.
            Int32 Carry = FillRuns > 0 ? 1 : 0;
            ExtraTurns += Math.Max(0, TransitsBeforeFill - Carry)
                + TransitsBetweenFills
                + Math.Max(0, GradeTurns - 1);
        }

        /// <summary>True for a blade-up connector. Cut, spread, and grade are work.</summary>
        /// <param name="Phase">Segment phase.</param>
        /// <returns>True when the segment can leave the field as a connector.</returns>
        private static Boolean IsConnector
            (
            LifecyclePlanner.Phase Phase
            )
        {
            return (Phase != LifecyclePlanner.Phase.Cut)
                && (Phase != LifecyclePlanner.Phase.Fill)
                && (Phase != LifecyclePlanner.Phase.Grade)
                && (Phase != LifecyclePlanner.Phase.Start)
                && (Phase != LifecyclePlanner.Phase.End);
        }

        /// <summary>True when any centerline point is outside the field mask.</summary>
        /// <param name="Segment">Connector to test.</param>
        /// <param name="Grid">Field mask. Null means the point is not outside.</param>
        /// <returns>True when the connector leaves the field.</returns>
        private static Boolean LeavesField
            (
            LifecyclePlanner.Segment Segment,
            Grid Grid
            )
        {
            if ((Grid == null) || (Segment.Points == null))
            {
                return false;
            }

            foreach ((Double X, Double Y) Point in Segment.Points)
            {
                if (!Grid.ContainsWorldXy(Point.X, Point.Y))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Largest connector-to-work ratio on a bulk route. Packing, cleanup,
        /// and finishing are not bulk.
        /// </summary>
        /// <param name="Result">Completed plan.</param>
        /// <param name="Passes">Routes in drive order.</param>
        /// <returns>The route number and the ratio. Route 0 means there was no bulk route.</returns>
        private static (Int32 Route, Double Ratio) WorstBulkConnector
            (
            HaulBuilderResult Result,
            List<Pass> Passes
            )
        {
            Int32 BestRoute = 0;
            Double BestRatio = -1.0;
            if ((Passes == null)
                || (Result.LifecycleGuidance == null)
                || (Result.LifecycleGuidance.Segments == null))
            {
                return (0, 0.0);
            }

            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                if ((Pass == null) || Pass.Finishing)
                {
                    continue;
                }

                Boolean Packed = (Pass.SoilSource == RouteSoilSource.Packing)
                    || (Pass.SoilSource == RouteSoilSource.Cleanup);
                if (Packed)
                {
                    continue;
                }

                Int32 RouteNumber = Index + 1;
                Double Connector = 0.0;
                Double Work = 0.0;
                foreach (LifecyclePlanner.Segment Segment in Result.LifecycleGuidance.Segments)
                {
                    if ((Segment == null) || (Segment.RouteNumber != RouteNumber))
                    {
                        continue;
                    }

                    Double Length = PolylineLength(Segment.Points);
                    if ((Segment.Phase == LifecyclePlanner.Phase.Cut)
                        || (Segment.Phase == LifecyclePlanner.Phase.Fill)
                        || (Segment.Phase == LifecyclePlanner.Phase.Grade))
                    {
                        Work += Length;
                    }
                    else if ((Segment.Phase != LifecyclePlanner.Phase.Start)
                        && (Segment.Phase != LifecyclePlanner.Phase.End))
                    {
                        Connector += Length;
                    }
                }

                if (!(Work > 0.0))
                {
                    continue;
                }

                Double Ratio = Connector / Work;
                if (Ratio > BestRatio)
                {
                    BestRatio = Ratio;
                    BestRoute = RouteNumber;
                }
            }

            if (BestRoute == 0)
            {
                return (0, 0.0);
            }

            return (BestRoute, BestRatio);
        }

        /// <summary>Length of a polyline, in metres.</summary>
        /// <param name="Points">Centerline. Null or a single point has length zero.</param>
        /// <returns>Metres.</returns>
        private static Double PolylineLength
            (
            List<(Double X, Double Y)> Points
            )
        {
            if ((Points == null) || (Points.Count < 2))
            {
                return 0.0;
            }

            Double Length = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Length += Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }

            return Length;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

namespace HaulBuilder
{
    /// <summary>
    /// Counts repaired connectors whose centreline leaves the field.
    /// The published join is unchanged. A second repair that refuses those
    /// curves is kept only so the warning count can be compared.
    /// </summary>
    internal static class LeaveFieldMeasure
    {
        /// <summary>Connectors measured on this run. Null until <see cref="Begin"/>.</summary>
        private static readonly AsyncLocal<Report> Current = new AsyncLocal<Report>();

        /// <summary>
        /// Segments whose published centreline was written by the join repair.
        /// Planning does not read this set. It exists so a later measurement can
        /// name the code path without rebuilding the haul list.
        /// </summary>
        private static readonly AsyncLocal<HashSet<LifecyclePlanner.Segment>> JoinRepaired =
            new AsyncLocal<HashSet<LifecyclePlanner.Segment>>();

        /// <summary>True on the shadow repair that must not leave the mask.</summary>
        private static readonly AsyncLocal<Boolean> RejectOutside = new AsyncLocal<Boolean>();

        /// <summary>True when the shadow repair is running and must not record connectors.</summary>
        private static readonly AsyncLocal<Int32> ShadowDepth = new AsyncLocal<Int32>();

        /// <summary>
        /// True when a tangent curve that leaves the mask must be rejected.
        /// The published repair leaves this false.
        /// </summary>
        internal static Boolean RejectsOutsidePaths => RejectOutside.Value;

        /// <summary>Starts a fresh count for the run now executing.</summary>
        internal static void Begin
            (
            )
        {
            Current.Value = new Report();
            // A new set per run. The previous run's segments must not stay marked.
            JoinRepaired.Value = new HashSet<LifecyclePlanner.Segment>();
        }

        /// <summary>
        /// Remembers that join repair wrote this segment's centreline.
        /// The points are not changed. A run that never called <see cref="Begin"/> records nothing.
        /// </summary>
        /// <param name="Segment">Segment the repair inserted or rewrote.</param>
        internal static void MarkJoinRepair
            (
            LifecyclePlanner.Segment Segment
            )
        {
            HashSet<LifecyclePlanner.Segment>? Set = JoinRepaired.Value;
            if ((Set == null) || (Segment == null))
            {
                return;
            }

            Set.Add(Segment);
        }

        /// <summary>
        /// True when join repair wrote this segment during the current run.
        /// </summary>
        /// <param name="Segment">Published lifecycle segment.</param>
        /// <returns>True when <see cref="MarkJoinRepair"/> saw this instance.</returns>
        internal static Boolean WasJoinRepair
            (
            LifecyclePlanner.Segment Segment
            )
        {
            HashSet<LifecyclePlanner.Segment>? Set = JoinRepaired.Value;
            return (Set != null) && (Segment != null) && Set.Contains(Segment);
        }

        /// <summary>The count for this run, or null when <see cref="Begin"/> was not called.</summary>
        internal static Report CurrentReport => Current.Value;

        /// <summary>
        /// The shadow repair rejects curves that leave the mask.
        /// Disposing restores the published rule.
        /// </summary>
        /// <returns>The scope to dispose.</returns>
        internal static IDisposable ForbidLeaving
            (
            )
        {
            Boolean Previous = RejectOutside.Value;
            Int32 PreviousDepth = ShadowDepth.Value;
            RejectOutside.Value = true;
            ShadowDepth.Value = PreviousDepth + 1;
            return new Restore(Previous, PreviousDepth);
        }

        /// <summary>
        /// Records every connector on the published lifecycle that leaves the mask.
        /// Transit, the return, the grade turn, and a manual assist are connectors.
        /// A lineup or a blade-down run is not. The shadow repair does not call this.
        /// </summary>
        /// <param name="Field">Field mask. Null records nothing.</param>
        /// <param name="Segments">Published lifecycle in drive order. Null records nothing.</param>
        internal static void NoteLifecycle
            (
            Grid? Field,
            IReadOnlyList<LifecyclePlanner.Segment>? Segments
            )
        {
            if ((Field == null) || (Segments == null) || (ShadowDepth.Value > 0))
            {
                return;
            }

            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if ((Segment == null) || (Segment.Points == null) || !IsConnector(Segment.Phase))
                {
                    continue;
                }

                NoteConnector(Field, Segment.Points, Segment.RouteNumber, Segment.Phase);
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

        /// <summary>
        /// Records one connector when any of its centreline leaves the mask.
        /// A connector that stays inside is ignored. The shadow repair does not record.
        /// </summary>
        /// <param name="Field">Field mask.</param>
        /// <param name="Path">Rebuilt centreline.</param>
        /// <param name="RouteNumber">One-based haul that owns the connector.</param>
        /// <param name="Phase">Phase the connector kept.</param>
        internal static void NoteConnector
            (
            Grid Field,
            List<(Double X, Double Y)> Path,
            Int32 RouteNumber,
            LifecyclePlanner.Phase Phase
            )
        {
            Report Report = Current.Value;
            if ((Report == null) || (ShadowDepth.Value > 0) || (Field == null) || (Path == null) || (Path.Count < 2))
            {
                return;
            }

            Double Metres = 0.0;
            Double Farthest = 0.0;
            String FarthestSide = String.Empty;
            Boolean North = false;
            Boolean East = false;
            Boolean South = false;
            Boolean West = false;
            Boolean Any = false;
            for (Int32 Index = 1; Index < Path.Count; Index += 1)
            {
                (Double X, Double Y) From = Path[Index - 1];
                (Double X, Double Y) To = Path[Index];
                Boolean FromOut = !Field.ContainsWorldXy(From.X, From.Y);
                Boolean ToOut = !Field.ContainsWorldXy(To.X, To.Y);
                Double Dx = To.X - From.X;
                Double Dy = To.Y - From.Y;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (!FromOut && !ToOut)
                {
                    continue;
                }

                Any = true;
                if (FromOut && ToOut)
                {
                    Metres += Length;
                }
                else
                {
                    // The sample is dense. The outside share of a straddling step is half, which is enough for the total.
                    Metres += Length * 0.5;
                }

                if (FromOut)
                {
                    Consider(Field, From.X, From.Y, ref Farthest, ref FarthestSide, ref North, ref East, ref South, ref West);
                }

                if (ToOut)
                {
                    Consider(Field, To.X, To.Y, ref Farthest, ref FarthestSide, ref North, ref East, ref South, ref West);
                }
            }

            if (!Any)
            {
                return;
            }

            Report.ConnectorCount += 1;
            Report.OutsideMetres += Metres;
            if (Farthest > Report.FarthestMetres)
            {
                Report.FarthestMetres = Farthest;
                Report.FarthestSide = FarthestSide;
                Report.FarthestRoute = RouteNumber;
                Report.FarthestPhase = Phase.ToString();
            }

            if (North)
            {
                Report.North += 1;
            }

            if (East)
            {
                Report.East += 1;
            }

            if (South)
            {
                Report.South += 1;
            }

            if (West)
            {
                Report.West += 1;
            }
        }

        /// <summary>Stores the warning count of the repair that was not allowed to leave.</summary>
        /// <param name="Count">Drivability warnings on that lifecycle. Negative means it was not measured.</param>
        internal static void SetForbiddenWarnings
            (
            Int32 Count
            )
        {
            if (Current.Value == null)
            {
                return;
            }

            Current.Value.WarningsIfLeavingForbidden = Count;
        }

        /// <summary>Updates the farthest point and the sides this connector touches.</summary>
        /// <param name="Field">Field mask.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <param name="Farthest">Farthest distance so far, in metres.</param>
        /// <param name="FarthestSide">Side of that point.</param>
        /// <param name="North">Set when a point is north of the mask.</param>
        /// <param name="East">Set when a point is east of the mask.</param>
        /// <param name="South">Set when a point is south of the mask.</param>
        /// <param name="West">Set when a point is west of the mask.</param>
        private static void Consider
            (
            Grid Field,
            Double X,
            Double Y,
            ref Double Farthest,
            ref String FarthestSide,
            ref Boolean North,
            ref Boolean East,
            ref Boolean South,
            ref Boolean West
            )
        {
            Double Distance = Field.MetresOutside(X, Y, out String Side);
            if (Distance > Farthest)
            {
                Farthest = Distance;
                FarthestSide = Side;
            }

            if (String.Equals(Side, "north", StringComparison.Ordinal))
            {
                North = true;
            }
            else if (String.Equals(Side, "east", StringComparison.Ordinal))
            {
                East = true;
            }
            else if (String.Equals(Side, "south", StringComparison.Ordinal))
            {
                South = true;
            }
            else if (String.Equals(Side, "west", StringComparison.Ordinal))
            {
                West = true;
            }
        }

        /// <summary>One run's leaving connectors.</summary>
        internal sealed class Report
        {
            /// <summary>Initializes an empty count. A negative warning count means the shadow repair did not run.</summary>
            public Report
                (
                )
            {
                FarthestSide = String.Empty;
                FarthestPhase = String.Empty;
                WarningsIfLeavingForbidden = -1;
            }

            /// <summary>Gets how many rebuilt connectors leave the mask.</summary>
            public Int32 ConnectorCount { get; set; }

            /// <summary>Gets metres of those centrelines that sit outside the mask.</summary>
            public Double OutsideMetres { get; set; }

            /// <summary>Gets the farthest any outside point sits from the mask, in metres.</summary>
            public Double FarthestMetres { get; set; }

            /// <summary>Gets the side of that farthest point.</summary>
            public String FarthestSide { get; set; }

            /// <summary>Gets the haul that owns the farthest point.</summary>
            public Int32 FarthestRoute { get; set; }

            /// <summary>Gets the phase of that connector.</summary>
            public String FarthestPhase { get; set; }

            /// <summary>Gets connectors that reach north of the mask.</summary>
            public Int32 North { get; set; }

            /// <summary>Gets connectors that reach east of the mask.</summary>
            public Int32 East { get; set; }

            /// <summary>Gets connectors that reach south of the mask.</summary>
            public Int32 South { get; set; }

            /// <summary>Gets connectors that reach west of the mask.</summary>
            public Int32 West { get; set; }

            /// <summary>Gets drivability warnings if those curves had been refused. Negative when not measured.</summary>
            public Int32 WarningsIfLeavingForbidden { get; set; }

            /// <summary>Sides that at least one connector reached, in compass order.</summary>
            public String Sides
            {
                get
                {
                    List<String> Names = new List<String>();
                    if (North > 0)
                    {
                        Names.Add("north");
                    }

                    if (East > 0)
                    {
                        Names.Add("east");
                    }

                    if (South > 0)
                    {
                        Names.Add("south");
                    }

                    if (West > 0)
                    {
                        Names.Add("west");
                    }

                    return Names.Count == 0 ? "none" : String.Join(", ", Names);
                }
            }

            /// <summary>One line for the trace and the results table.</summary>
            /// <returns>The summary.</returns>
            public String Format
                (
                )
            {
                String Warnings = WarningsIfLeavingForbidden < 0
                    ? "not measured"
                    : WarningsIfLeavingForbidden.ToString(CultureInfo.InvariantCulture);
                return String.Format(
                    CultureInfo.InvariantCulture,
                    "Leaving connectors: {0}, outside {1:F1} m, farthest {2:F2} m {3} on route {4} {5}. Sides: {6} (north {7}, east {8}, south {9}, west {10}). Warnings if leaving were forbidden: {11}.",
                    ConnectorCount,
                    OutsideMetres,
                    FarthestMetres,
                    FarthestSide,
                    FarthestRoute,
                    FarthestPhase,
                    Sides,
                    North,
                    East,
                    South,
                    West,
                    Warnings);
            }
        }

        /// <summary>Restores the published leave rule and the shadow depth.</summary>
        private sealed class Restore : IDisposable
        {
            /// <summary>Previous reject flag.</summary>
            private readonly Boolean Previous;

            /// <summary>Previous shadow depth.</summary>
            private readonly Int32 PreviousDepth;

            /// <summary>True after the first dispose.</summary>
            private Boolean Disposed;

            /// <summary>Initializes the restore.</summary>
            /// <param name="Previous">Reject flag to put back.</param>
            /// <param name="PreviousDepth">Shadow depth to put back.</param>
            public Restore
                (
                Boolean Previous,
                Int32 PreviousDepth
                )
            {
                this.Previous = Previous;
                this.PreviousDepth = PreviousDepth;
            }

            /// <summary>Restores the published repair.</summary>
            public void Dispose
                (
                )
            {
                if (Disposed)
                {
                    return;
                }

                RejectOutside.Value = Previous;
                ShadowDepth.Value = PreviousDepth;
                Disposed = true;
            }
        }
    }
}

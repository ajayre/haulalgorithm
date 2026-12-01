using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Measures blade-up driving between cut pieces on a published haul.
    /// The lifecycle is read. The haul list is not changed.
    /// </summary>
    internal static class BladeUpMeasure
    {
        /// <summary>
        /// Writes the total and the longest haul onto the result.
        /// A run with no lifecycle records zero.
        /// </summary>
        /// <param name="Result">Run that receives the figures.</param>
        internal static void Attach
            (
            HaulBuilderResult Result
            )
        {
            if (Result == null)
            {
                return;
            }

            (Double TotalM, Double MaxM) = BetweenCuts(Result.LifecycleGuidance?.Segments);
            Result.BladeUpTotalM = TotalM;
            Result.BladeUpMaxM = MaxM;
        }

        /// <summary>
        /// Sums blade-up that sits between two cut segments of the same haul.
        /// The haul to the fill, the grade, and the return to the next haul are not included.
        /// </summary>
        /// <param name="Segments">Lifecycle segments in drive order. Null is an empty plan.</param>
        /// <returns>The total across hauls, and the most one haul drives.</returns>
        internal static (Double TotalM, Double MaxM) BetweenCuts
            (
            IReadOnlyList<LifecyclePlanner.Segment>? Segments
            )
        {
            if ((Segments == null) || (Segments.Count == 0))
            {
                return (0.0, 0.0);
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

            Double TotalM = 0.0;
            Double MaxM = 0.0;
            foreach (List<LifecyclePlanner.Segment> Group in ByRoute.Values)
            {
                Double HaulM = OneHaul(Group);
                TotalM += HaulM;
                if (HaulM > MaxM)
                {
                    MaxM = HaulM;
                }
            }

            return (TotalM, MaxM);
        }

        /// <summary>
        /// Blade-up metres between the cut pieces of one haul.
        /// </summary>
        /// <param name="Segments">That haul's segments, in drive order.</param>
        /// <returns>The metres. Zero when the haul has one cut piece.</returns>
        private static Double OneHaul
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            Double HaulM = 0.0;
            Double PendingM = 0.0;
            Boolean AfterCut = false;
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (Segment.Phase == LifecyclePlanner.Phase.Cut)
                {
                    // Pending is the exit, the connector, and the next lineup. It counts only when another cut follows.
                    if (AfterCut)
                    {
                        HaulM += PendingM;
                    }

                    PendingM = 0.0;
                    AfterCut = true;
                    continue;
                }

                if (AfterCut && !Segment.BladeDown)
                {
                    PendingM += LengthM(Segment.Points);
                }
                else if (Segment.BladeDown)
                {
                    // Fill or grade ends the loading. The pending path is the haul, not a hop between cut pieces.
                    PendingM = 0.0;
                    AfterCut = false;
                }
            }

            return HaulM;
        }

        /// <summary>
        /// Polyline length of one segment.
        /// </summary>
        /// <param name="Points">Centreline. Null or a single point is zero.</param>
        /// <returns>Metres.</returns>
        private static Double LengthM
            (
            IReadOnlyList<(Double X, Double Y)> Points
            )
        {
            if ((Points == null) || (Points.Count < 2))
            {
                return 0.0;
            }

            Double Sum = 0.0;
            for (Int32 Index = 1; Index < Points.Count; Index += 1)
            {
                Double Dx = Points[Index].X - Points[Index - 1].X;
                Double Dy = Points[Index].Y - Points[Index - 1].Y;
                Sum += Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }

            return Sum;
        }
    }
}

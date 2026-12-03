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
        /// Writes the total, the longest hop, and the longest haul onto the result.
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

            (Double TotalM, Double MaxGapM, Double MaxHaulM) =
                BetweenCuts(Result.LifecycleGuidance?.Segments);
            Result.BladeUpTotalM = TotalM;
            Result.BladeUpMaxM = MaxGapM;
            Result.BladeUpHaulMaxM = MaxHaulM;
            Double CapM = Result.Options?.MaxBladeUpTransitM ?? 0.0;
            // Five percent is the tolerance the published path is allowed past the cap.
            Result.BladeUpGapsOverCap = CapM > 0.0
                ? CountOver(Result.LifecycleGuidance?.Segments, CapM * 1.05)
                : 0;
        }

        /// <summary>
        /// Counts published cut-to-cut hops longer than a limit.
        /// </summary>
        /// <param name="Segments">Lifecycle in drive order.</param>
        /// <param name="LimitM">A hop longer than this is counted.</param>
        /// <returns>The count. Zero when there is no lifecycle.</returns>
        internal static Int32 CountOver
            (
            IReadOnlyList<LifecyclePlanner.Segment>? Segments,
            Double LimitM
            )
        {
            if ((Segments == null) || (Segments.Count == 0))
            {
                return 0;
            }

            Int32 Over = 0;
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

            foreach (List<LifecyclePlanner.Segment> Group in ByRoute.Values)
            {
                Over += HopsOver(Group, LimitM);
            }

            return Over;
        }

        /// <summary>Counts hops on one haul that are longer than the limit.</summary>
        /// <param name="Segments">That haul, in drive order.</param>
        /// <param name="LimitM">A hop longer than this is counted.</param>
        /// <returns>The count.</returns>
        private static Int32 HopsOver
            (
            List<LifecyclePlanner.Segment> Segments,
            Double LimitM
            )
        {
            Int32 Over = 0;
            Double PendingM = 0.0;
            Boolean AfterCut = false;
            foreach (LifecyclePlanner.Segment Segment in Segments)
            {
                if (Segment.Phase == LifecyclePlanner.Phase.Cut)
                {
                    if (AfterCut && (PendingM > LimitM))
                    {
                        Over += 1;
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
                    PendingM = 0.0;
                    AfterCut = false;
                }
            }

            return Over;
        }

        /// <summary>
        /// Sums blade-up that sits between two cut segments of the same haul.
        /// The haul to the fill, the grade, and the return to the next haul are not included.
        /// </summary>
        /// <param name="Segments">Lifecycle segments in drive order. Null is an empty plan.</param>
        /// <returns>
        /// The total across hauls, the longest single hop, and the most one haul drives.
        /// </returns>
        internal static (Double TotalM, Double MaxGapM, Double MaxHaulM) BetweenCuts
            (
            IReadOnlyList<LifecyclePlanner.Segment>? Segments
            )
        {
            if ((Segments == null) || (Segments.Count == 0))
            {
                return (0.0, 0.0, 0.0);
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
            Double MaxGapM = 0.0;
            Double MaxHaulM = 0.0;
            foreach (List<LifecyclePlanner.Segment> Group in ByRoute.Values)
            {
                (Double HaulM, Double GapM) = OneHaul(Group);
                TotalM += HaulM;
                if (GapM > MaxGapM)
                {
                    MaxGapM = GapM;
                }

                // The cap is one hop. The haul total is reported beside it, not used as the cap.
                if (HaulM > MaxHaulM)
                {
                    MaxHaulM = HaulM;
                }
            }

            return (TotalM, MaxGapM, MaxHaulM);
        }

        /// <summary>
        /// Blade-up metres between the cut pieces of one haul.
        /// </summary>
        /// <param name="Segments">That haul's segments, in drive order.</param>
        /// <returns>The sum of the hops, and the longest one hop. Both are zero when the haul has one cut piece.</returns>
        private static (Double SumM, Double MaxGapM) OneHaul
            (
            List<LifecyclePlanner.Segment> Segments
            )
        {
            Double HaulM = 0.0;
            Double MaxGapM = 0.0;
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
                        if (PendingM > MaxGapM)
                        {
                            MaxGapM = PendingM;
                        }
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

            return (HaulM, MaxGapM);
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

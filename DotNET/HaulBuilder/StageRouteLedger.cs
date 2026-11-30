using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Counts routes as each stage builds them, then compares that with the
    /// published haul list. A route that is no longer its own haul stays in the
    /// table with a reason.
    /// </summary>
    internal static class StageRouteLedger
    {
        /// <summary>
        /// Stage rows, in plan order. A stage with no routes is still reported.
        /// </summary>
        private static readonly String[] STAGES =
        {
            "flow",
            "clusters",
            "thin-cut",
            "road",
            "correcting",
            "cleanup",
            "sweep-up",
        };

        /// <summary>
        /// Records the routes a stage has just built.
        /// </summary>
        /// <param name="Result">Run that keeps the built-route labels.</param>
        /// <param name="Passes">Routes that stage produced. Null is nothing.</param>
        internal static void Remember
            (
            HaulBuilderResult Result,
            IEnumerable<Pass> Passes
            )
        {
            if ((Result == null) || (Passes == null))
            {
                return;
            }

            foreach (Pass Pass in Passes)
            {
                if (Pass == null)
                {
                    continue;
                }

                Result.BuiltStageLabels.Add(NameOf(Pass));
            }
        }

        /// <summary>
        /// Fills <see cref="HaulBuilderResult.StageRoutes"/> from the built labels
        /// and the published haul list, and writes one line per stage.
        /// </summary>
        /// <param name="Result">Completed run. The published route may be null.</param>
        internal static void Finish
            (
            HaulBuilderResult Result
            )
        {
            if (Result == null)
            {
                return;
            }

            Dictionary<String, Int32> Built = new Dictionary<String, Int32>(StringComparer.Ordinal);
            Dictionary<String, Int32> Published = new Dictionary<String, Int32>(StringComparer.Ordinal);
            foreach (String Stage in STAGES)
            {
                Built[Stage] = 0;
                Published[Stage] = 0;
            }

            foreach (String Label in Result.BuiltStageLabels)
            {
                if (!Built.ContainsKey(Label))
                {
                    Built[Label] = 0;
                    Published[Label] = 0;
                }

                Built[Label] += 1;
            }

            if ((Result.Route != null) && (Result.Route.OrderedPasses != null))
            {
                foreach (Pass Pass in Result.Route.OrderedPasses)
                {
                    if (Pass == null)
                    {
                        continue;
                    }

                    String Label = NameOf(Pass);
                    if (!Published.ContainsKey(Label))
                    {
                        Built[Label] = 0;
                        Published[Label] = 0;
                    }

                    Published[Label] += 1;
                }
            }

            List<StageRouteCount> Rows = new List<StageRouteCount>();
            foreach (String Stage in Built.Keys)
            {
                Int32 BuiltCount = Built[Stage];
                Int32 PublishedCount = Published[Stage];
                Int32 NotPublished = Math.Max(0, BuiltCount - PublishedCount);
                String Reason = "";
                if (NotPublished > 0)
                {
                    // The soil was packed onto a haul that is still published, or the route was dropped.
                    Reason = "packed into another haul or dropped from this stage; the soil stays on the haul that received the cells";
                }
                else if (PublishedCount > BuiltCount)
                {
                    // The blade-up cap divided a haul. Pieces that fit the cap stay together.
                    Reason = "split where blade-up transit would pass the cap";
                }

                Rows.Add(new StageRouteCount(Stage, BuiltCount, PublishedCount, NotPublished, Reason));
                Result.Messages.Add(String.Format(
                    CultureInfo.InvariantCulture,
                    "stage {0}: built {1}, published {2}, not published {3}. {4}",
                    Stage,
                    BuiltCount,
                    PublishedCount,
                    NotPublished,
                    Reason));
            }

            Result.StageRoutes = Rows;
        }

        /// <summary>
        /// Stage label used by the haul report. Cleanup and the land plane keep their own rows.
        /// </summary>
        /// <param name="Pass">One haul.</param>
        /// <returns>The stage name.</returns>
        private static String NameOf
            (
            Pass Pass
            )
        {
            if ((Pass.SoilSource == RouteSoilSource.SweepUp) || Pass.Finishing)
            {
                return "sweep-up";
            }

            if (Pass.SoilSource == RouteSoilSource.Cleanup)
            {
                return "cleanup";
            }

            switch (Pass.Stage)
            {
                case HaulStage.Clusters:
                    return "clusters";
                case HaulStage.ThinCut:
                    return "thin-cut";
                case HaulStage.Correcting:
                    return "correcting";
                case HaulStage.Road:
                    return "road";
                default:
                    return "flow";
            }
        }
    }
}

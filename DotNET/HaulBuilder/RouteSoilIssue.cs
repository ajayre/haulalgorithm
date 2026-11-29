using System;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// One route whose cut bank volume does not match the volume it spreads.
    /// </summary>
    public sealed class RouteSoilIssue
    {
        /// <summary>
        /// Initializes one imbalance.
        /// </summary>
        /// <param name="RouteNumber">Published route number, starting at 1.</param>
        /// <param name="Stage">Haul stage stored on the route.</param>
        /// <param name="Source">Planner that last placed the soil.</param>
        /// <param name="LastTouchedRoute">
        /// Route number that owned the soil before this route, or this route when it was not moved.
        /// </param>
        /// <param name="CutBcy">Cut bank volume, in BCY.</param>
        /// <param name="SpreadBcy">Spread bank volume, in BCY.</param>
        /// <param name="TinyLoad">True when the cut is under one percent of the bowl.</param>
        /// <param name="BowlBcy">Bowl capacity in BCY. Used by the tiny-load warning.</param>
        public RouteSoilIssue
            (
            Int32 RouteNumber,
            HaulStage Stage,
            RouteSoilSource Source,
            Int32 LastTouchedRoute,
            Double CutBcy,
            Double SpreadBcy,
            Boolean TinyLoad = false,
            Double BowlBcy = 0.0
            )
        {
            this.RouteNumber = RouteNumber;
            this.Stage = Stage;
            this.Source = Source;
            this.LastTouchedRoute = LastTouchedRoute;
            this.CutBcy = CutBcy;
            this.SpreadBcy = SpreadBcy;
            this.TinyLoad = TinyLoad;
            this.BowlBcy = BowlBcy;
        }

        /// <summary>Gets the published route number, starting at 1.</summary>
        public Int32 RouteNumber { get; }

        /// <summary>Gets the haul stage stored on the route.</summary>
        public HaulStage Stage { get; }

        /// <summary>Gets the planner that last placed the soil.</summary>
        public RouteSoilSource Source { get; }

        /// <summary>
        /// Gets the route that last owned the soil before this route.
        /// When the soil was not moved, this is <see cref="RouteNumber"/>.
        /// </summary>
        public Int32 LastTouchedRoute { get; }

        /// <summary>Gets the cut bank volume, in BCY.</summary>
        public Double CutBcy { get; }

        /// <summary>Gets the spread bank volume, in BCY.</summary>
        public Double SpreadBcy { get; }

        /// <summary>Gets whether the cut is under one percent of the bowl.</summary>
        public Boolean TinyLoad { get; }

        /// <summary>Gets the bowl capacity used for the tiny-load warning, in BCY.</summary>
        public Double BowlBcy { get; }

        /// <summary>
        /// Gets the Designer warning line for this route.
        /// </summary>
        public String Warning
        {
            get
            {
                if (TinyLoad)
                {
                    return String.Format(
                        CultureInfo.InvariantCulture,
                        "WARNING: route load: route {0} stage {1} source {2} cut {3:F3} BCY is under 1% of the bowl ({4:F3} BCY).",
                        RouteNumber,
                        RouteSoilBalance.StageLabel(Stage),
                        RouteSoilBalance.SourceLabel(Source),
                        CutBcy,
                        BowlBcy);
                }

                return String.Format(
                    CultureInfo.InvariantCulture,
                    "WARNING: route soil balance: route {0} stage {1} source {2} cut {3:F3} BCY spread {4:F3} BCY (last touched by route {5}).",
                    RouteNumber,
                    RouteSoilBalance.StageLabel(Stage),
                    RouteSoilBalance.SourceLabel(Source),
                    CutBcy,
                    SpreadBcy,
                    LastTouchedRoute);
            }
        }
    }
}

using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Applies the publish floor, then the residue sweep, to one list of hauls.
    /// Both are off by default. Off leaves the list untouched, including top-up packing.
    /// </summary>
    internal static class PublishFloor
    {
        /// <summary>What one apply call removed and what the sweep put back.</summary>
        internal sealed class Outcome
        {
            /// <summary>Hauls the floor removed.</summary>
            public Int32 Dropped;

            /// <summary>Load those hauls were carrying, in bank cubic yards.</summary>
            public Double DroppedBcy;

            /// <summary>Hauls the sweep published.</summary>
            public Int32 Swept;

            /// <summary>Load those hauls carry, in bank cubic yards.</summary>
            public Double SweptBcy;

            /// <summary>True when the list gained or lost a haul.</summary>
            public Boolean Changed;
        }

        /// <summary>
        /// Drops hauls under the floor, then packs leftover scraper-depth cells
        /// into hauls that meet the same floor. The sweep reads <paramref name="Earlier"/>
        /// as already hauled, so a cleanup list does not take the main plan's cells.
        /// </summary>
        /// <param name="Passes">Hauls to edit. The sweep appends here.</param>
        /// <param name="Earlier">Hauls already published that are not in <paramref name="Passes"/>. Null when there are none.</param>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Options">This run's floor, sweep, and bowl.</param>
        /// <returns>The counts. Changed is false when both options are off.</returns>
        internal static Outcome Apply
            (
            List<Pass>? Passes,
            IReadOnlyList<Pass>? Earlier,
            Grid Grid,
            HaulBuilderOptions Options
            )
        {
            Outcome Result = new Outcome();
            if ((Passes == null) || (Options == null))
            {
                return Result;
            }

            if (!(Options.MinTripLoadPct > 0.0) && !Options.ResidueSweep)
            {
                return Result;
            }

            Double Swell = Options.SwellFactor > 0.0 ? Options.SwellFactor : 1.0;
            Double Bowl = Options.ScraperCapacityLcy / Swell;
            if (Options.MinTripLoadPct > 0.0)
            {
                MinimumLoadGate.DropResult Dropped = MinimumLoadGate.Drop(
                    Passes,
                    Bowl,
                    Options.MinTripLoadPct);
                Result.Dropped = Dropped.Count;
                Result.DroppedBcy = Dropped.LoadBcy;
            }

            if (Options.ResidueSweep)
            {
                List<Pass> Published = new List<Pass>();
                if (Earlier != null)
                {
                    Published.AddRange(Earlier);
                }

                Published.AddRange(Passes);
                List<Pass> Built = ResidueSweep.Collect(Grid, Published, Options);
                foreach (Pass Pass in Built)
                {
                    Passes.Add(Pass);
                    Result.Swept += 1;
                    Result.SweptBcy += Pass.LoadBcy;
                }
            }

            Result.Changed = (Result.Dropped > 0) || (Result.Swept > 0);
            return Result;
        }
    }
}

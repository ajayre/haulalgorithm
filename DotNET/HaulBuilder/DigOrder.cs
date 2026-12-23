using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Keeps the drive order in step with the digging. The travel sort may drive any load
    /// next, but a load that finishes a spot was planned for the ground earlier loads leave
    /// behind. Driven first, it digs their dirt, and they then run part empty.
    /// </summary>
    internal static class DigOrder
    {
        /// <summary>Share of a full lift below which a load is taken to finish the cell.</summary>
        private const Double FULL_LIFT_SHARE = 0.9;

        /// <summary>
        /// Moves each load behind the loads it depends on. Everything else stays in travel order.
        /// </summary>
        /// <param name="Route">Travel order. Its numbers are indexes into the planned loads.</param>
        /// <param name="Passes">Loads in the order they were planned.</param>
        /// <param name="MaxDepthM">One full lift, in metres.</param>
        /// <param name="Obstacles">Exclusion obstacles, for the empty distance.</param>
        /// <returns>The route to drive.</returns>
        internal static Route Apply
            (
            Route Route,
            IReadOnlyList<Pass> Passes,
            Double MaxDepthM,
            ObstacleField Obstacles
            )
        {
            List<Int32>[] Before = Needs(Passes, MaxDepthM);
            List<Int32> Wanted = new List<Int32>(Route.Order.Count);
            // Correcting picks up what the main loads missed, so it follows all of them.
            foreach (Int32 Index in Route.Order)
            {
                if (Passes[Index].Stage != HaulStage.Correcting) Wanted.Add(Index);
            }

            foreach (Int32 Index in Route.Order)
            {
                if (Passes[Index].Stage == HaulStage.Correcting) Wanted.Add(Index);
            }

            Boolean[] Listed = new Boolean[Passes.Count];
            foreach (Int32 Index in Wanted)
            {
                Listed[Index] = true;
            }

            Boolean[] Done = new Boolean[Passes.Count];
            List<Int32> Order = new List<Int32>(Wanted.Count);
            Stack<(Int32 Load, Int32 Next)> Open = new Stack<(Int32 Load, Int32 Next)>();
            foreach (Int32 First in Wanted)
            {
                Open.Push((First, 0));
                while (Open.Count > 0)
                {
                    (Int32 Load, Int32 Next) = Open.Pop();
                    if (Done[Load]) continue;
                    // A needed load was always planned earlier, so this cannot loop.
                    while ((Next < Before[Load].Count)
                        && (Done[Before[Load][Next]] || !Listed[Before[Load][Next]]))
                    {
                        Next += 1;
                    }

                    if (Next < Before[Load].Count)
                    {
                        Open.Push((Load, Next + 1));
                        Open.Push((Before[Load][Next], 0));
                        continue;
                    }

                    Done[Load] = true;
                    Order.Add(Load);
                }
            }

            List<Pass> Ordered = new List<Pass>(Order.Count);
            foreach (Int32 Index in Order)
            {
                Ordered.Add(Passes[Index]);
            }

            return new Route(Order, Ordered, Routing.CalculateDeadhead(Ordered, true, Obstacles));
        }

        /// <summary>
        /// Lists, for each load, the earlier loads that have to be driven first.
        /// Loads that take a full lift from a cell can trade places. The one that takes
        /// what is left cannot.
        /// </summary>
        /// <param name="Passes">Loads in the order they were planned.</param>
        /// <param name="MaxDepthM">One full lift, in metres.</param>
        /// <returns>Earlier loads for each load, in planned order.</returns>
        private static List<Int32>[] Needs
            (
            IReadOnlyList<Pass> Passes,
            Double MaxDepthM
            )
        {
            List<Int32>[] Before = new List<Int32>[Passes.Count];
            Dictionary<(Int32 Bx, Int32 By), List<Int32>> Cut = new Dictionary<(Int32 Bx, Int32 By), List<Int32>>();
            Dictionary<(Int32 Bx, Int32 By), List<Int32>> Fill = new Dictionary<(Int32 Bx, Int32 By), List<Int32>>();
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                SortedSet<Int32> Found = new SortedSet<Int32>();
                Collect(Passes[Index].CutCells, Cut, Index, MaxDepthM, Found);
                Collect(Passes[Index].FillCells, Fill, Index, MaxDepthM, Found);
                Before[Index] = new List<Int32>(Found);
            }

            return Before;
        }

        /// <summary>Adds the earlier loads one side of a load depends on, then records the load.</summary>
        /// <param name="Cells">Cells the load works on this side.</param>
        /// <param name="Seen">Loads already recorded for each cell.</param>
        /// <param name="Index">This load.</param>
        /// <param name="MaxDepthM">One full lift, in metres.</param>
        /// <param name="Found">Loads that have to be driven first.</param>
        private static void Collect
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Dictionary<(Int32 Bx, Int32 By), List<Int32>> Seen,
            Int32 Index,
            Double MaxDepthM,
            SortedSet<Int32> Found
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!Seen.TryGetValue(Entry.Cell, out List<Int32>? Loads))
                {
                    Loads = new List<Int32>();
                    Seen[Entry.Cell] = Loads;
                }

                if (Entry.DepthM < FULL_LIFT_SHARE * MaxDepthM)
                {
                    foreach (Int32 Earlier in Loads)
                    {
                        if (Earlier != Index) Found.Add(Earlier);
                    }
                }

                if ((Loads.Count == 0) || (Loads[Loads.Count - 1] != Index))
                {
                    Loads.Add(Index);
                }
            }
        }
    }
}

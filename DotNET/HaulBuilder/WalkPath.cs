using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HaulBuilder
{
    /// <summary>
    /// Where the blade centre was when a ribbon took each of its cells.
    /// Guidance draws the lane through these points, so the machine drives
    /// the line that was given credit instead of a line through cell centres.
    /// </summary>
    internal static class WalkPath
    {
        private sealed class Side
        {
            public readonly Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y, Double W)> Now =
                new Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y, Double W)>();
        }

        private static readonly ConditionalWeakTable<Double[,], Side> Sides =
            new ConditionalWeakTable<Double[,], Side>();

        private static readonly ConditionalWeakTable<
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>,
            Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>> Lanes =
            new ConditionalWeakTable<
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>,
                Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>>();

        /// <summary>Notes the blade centre, in cell coordinates, for one payment.</summary>
        /// <param name="Remaining">Depth array being worked. One per side.</param>
        /// <param name="Cell">Cell that paid.</param>
        /// <param name="X">Blade centre column.</param>
        /// <param name="Y">Blade centre row.</param>
        /// <param name="Weight">Depth credited by this step.</param>
        /// <param name="First">True on the first payment of this ribbon.</param>
        internal static void Note(Double[,] Remaining, (Int32 Bx, Int32 By) Cell, Double X, Double Y, Double Weight, Boolean First)
        {
            Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y, Double W)> Now = Sides.GetOrCreateValue(Remaining).Now;
            if (First || !Now.TryGetValue(Cell, out (Double X, Double Y, Double W) Was))
            {
                Was = (0.0, 0.0, 0.0);
            }

            Now[Cell] = (Was.X + (X * Weight), Was.Y + (Y * Weight), Was.W + Weight);
        }

        /// <summary>Fixes the path of a finished haul's cut or fill.</summary>
        /// <param name="Remaining">Depth array the ribbon worked.</param>
        /// <param name="Cells">Cells of the haul.</param>
        /// <param name="Grid">Field grid.</param>
        internal static void Keep(Double[,] Remaining, List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells, Grid Grid)
        {
            if (!Sides.TryGetValue(Remaining, out Side? Side)) return;
            Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)> Path =
                new Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!Side.Now.TryGetValue(Entry.Cell, out (Double X, Double Y, Double W) Sum) || !(Sum.W > 0.0)) continue;
                Path[Entry.Cell] = (
                    Grid.MinX + (Sum.X / Sum.W * Grid.GridSizeM),
                    Grid.MinY + (Sum.Y / Sum.W * Grid.GridSizeM));
            }

            Lanes.Remove(Cells);
            Lanes.Add(Cells, Path);
        }

        /// <summary>Copies a path to the rebuilt cell list of the same haul.</summary>
        /// <param name="From">List the path belongs to.</param>
        /// <param name="To">Rebuilt list.</param>
        internal static void Carry(List<((Int32 Bx, Int32 By) Cell, Double DepthM)> From, List<((Int32 Bx, Int32 By) Cell, Double DepthM)> To)
        {
            if ((From == null) || (To == null) || ReferenceEquals(From, To)) return;
            if (!Lanes.TryGetValue(From, out Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>? Path)) return;
            Lanes.Remove(To);
            Lanes.Add(To, Path);
            if (Drawn.TryGetValue(From, out List<CoveragePlanner.Run>? Runs))
            {
                Drawn.Remove(To);
                Drawn.Add(To, Runs);
            }
        }

        private static readonly ConditionalWeakTable<
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>,
            List<CoveragePlanner.Run>> Drawn =
            new ConditionalWeakTable<
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>,
                List<CoveragePlanner.Run>>();

        /// <summary>Fixes the lanes a haul was paid for. Guidance drives these and does not redraw them.</summary>
        /// <param name="Cells">Cells of the haul.</param>
        /// <param name="Runs">Drawn lanes, in the order of those cells.</param>
        internal static void KeepRuns(List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells, List<CoveragePlanner.Run> Runs)
        {
            Drawn.Remove(Cells);
            Drawn.Add(Cells, Runs);
            // A step that splices cells into the haul redraws it. It still follows the same line.
            Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)> Path =
                new Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>();
            Lanes.Remove(Cells);
            Lanes.Add(Cells, Path);
        }

        /// <summary>
        /// The lanes a haul was paid for, with the depths its list holds now.
        /// Null when the cells are no longer the ones that were paid.
        /// </summary>
        /// <param name="Cells">Cells of the haul.</param>
        /// <returns>Lanes in drive order.</returns>
        internal static List<CoveragePlanner.Run>? RunsOf(List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells)
        {
            if (!Drawn.TryGetValue(Cells, out List<CoveragePlanner.Run>? Kept)) return null;
            List<CoveragePlanner.Run> Runs = new List<CoveragePlanner.Run>(Kept.Count);
            Int32 At = 0;
            foreach (CoveragePlanner.Run Run in Kept)
            {
                if (At + Run.Cells.Count > Cells.Count) return null;
                for (Int32 Index = 0; Index < Run.Cells.Count; Index += 1)
                {
                    if (!Cells[At + Index].Cell.Equals(Run.Cells[Index].Cell)) return null;
                }

                Runs.Add(new CoveragePlanner.Run(
                    Cells.GetRange(At, Run.Cells.Count),
                    Run.StartXy,
                    Run.EndXy,
                    Run.HeadingDeg,
                    Run.MaximumLateralErrorM,
                    new List<(Double X, Double Y)>(Run.DrivePoints!)));
                At += Run.Cells.Count;
            }

            return At == Cells.Count ? Runs : null;
        }

        /// <summary>The path of a cell list, or null when the planner did not walk it.</summary>
        /// <param name="Cells">Cells of the haul.</param>
        /// <returns>Blade centres in world metres.</returns>
        internal static Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>? Of(List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells)
        {
            return Lanes.TryGetValue(Cells, out Dictionary<(Int32 Bx, Int32 By), (Double X, Double Y)>? Path) ? Path : null;
        }
    }
}
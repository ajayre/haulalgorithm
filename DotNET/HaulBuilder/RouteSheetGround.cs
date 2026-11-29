using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Ground left for a haul sheet. Each sheet is the survey minus every
    /// load already driven, so the colours move as the plan goes on.
    /// </summary>
    internal static class RouteSheetGround
    {
        /// <summary>
        /// Copies the survey. The copy is what the haul sheets then wear down.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <returns>Existing-minus-target, metres, indexed [row, column].</returns>
        public static Double[,] Survey
            (
            Grid Grid
            )
        {
            return Grid.Delta();
        }

        /// <summary>
        /// Ground the named route is about to touch. Earlier routes have
        /// already taken their cut and placed their fill.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Passes">Routes in drive order. Index 0 is route 1.</param>
        /// <param name="RouteNumber">One-based route the sheet is about to draw.</param>
        /// <returns>Existing-minus-target left before that route.</returns>
        public static Double[,] Before
            (
            Grid Grid,
            IReadOnlyList<Pass> Passes,
            Int32 RouteNumber
            )
        {
            Double[,] Ground = Survey(Grid);
            if ((Passes == null) || (RouteNumber <= 1))
            {
                return Ground;
            }

            // Route N is drawn on the ground left by routes 1..N-1.
            Int32 Last = Math.Min(RouteNumber - 1, Passes.Count);
            for (Int32 Index = 0; Index < Last; Index += 1)
            {
                Apply(Ground, Passes[Index]);
            }

            return Ground;
        }

        /// <summary>
        /// Takes this route's recorded cut off the ground and places its fill.
        /// Depths are the planner's take, not a fresh cut of whatever is left.
        /// </summary>
        /// <param name="Ground">Existing-minus-target, updated in place.</param>
        /// <param name="Pass">The route just drawn.</param>
        public static void Apply
            (
            Double[,] Ground,
            Pass Pass
            )
        {
            if ((Ground == null) || (Pass == null))
            {
                return;
            }

            if (Pass.CutCells != null)
            {
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
                {
                    Take(Ground, Entry.Cell.Bx, Entry.Cell.By, Entry.DepthM);
                }
            }

            if (Pass.FillCells != null)
            {
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
                {
                    Place(Ground, Entry.Cell.Bx, Entry.Cell.By, Entry.DepthM);
                }
            }
        }

        /// <summary>
        /// Lowers one cell by the cut this route recorded.
        /// </summary>
        /// <param name="Ground">Existing-minus-target.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <param name="DepthM">Depth taken, metres.</param>
        private static void Take
            (
            Double[,] Ground,
            Int32 Bx,
            Int32 By,
            Double DepthM
            )
        {
            if (!Inside(Ground, Bx, By))
            {
                return;
            }

            Double Residual = Ground[By, Bx];
            if (Double.IsNaN(Residual))
            {
                return;
            }

            Ground[By, Bx] = Residual - DepthM;
        }

        /// <summary>
        /// Raises one cell by the fill this route recorded.
        /// </summary>
        /// <param name="Ground">Existing-minus-target.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <param name="DepthM">Depth placed, metres.</param>
        private static void Place
            (
            Double[,] Ground,
            Int32 Bx,
            Int32 By,
            Double DepthM
            )
        {
            if (!Inside(Ground, Bx, By))
            {
                return;
            }

            Double Residual = Ground[By, Bx];
            if (Double.IsNaN(Residual))
            {
                return;
            }

            Ground[By, Bx] = Residual + DepthM;
        }

        /// <summary>
        /// True when the column and row address a cell.
        /// </summary>
        /// <param name="Ground">Existing-minus-target.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <returns>True when the indexes are inside.</returns>
        private static Boolean Inside
            (
            Double[,] Ground,
            Int32 Bx,
            Int32 By
            )
        {
            return (By >= 0)
                && (Bx >= 0)
                && (By < Ground.GetLength(0))
                && (Bx < Ground.GetLength(1));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HaulBuilder
{
    /// <summary>
    /// The ground under each grid cell, kept at sub-cell resolution so a blade
    /// that sweeps part of a cell cuts or fills only that part. The cell value
    /// in the remaining-depth array stays the mean of its samples, so every
    /// other part of the planner keeps reading cells as before.
    /// </summary>
    internal static class GroundSamples
    {
        /// <summary>Samples along each side of a cell (8 x 8, about 1 ft on an 8.5 ft grid).</summary>
        internal const Int32 SIDE = 8;

        /// <summary>Samples per cell.</summary>
        internal const Int32 COUNT = SIDE * SIDE;

        /// <summary>A mean this close to the cell value is in step.</summary>
        private const Double SYNC_TOLERANCE_M = 1e-9;

        /// <summary>
        /// Slot after the samples. It holds the cell value they were last brought in step with,
        /// or NaN once a blade has changed them. A probe reads the same cells many times, and
        /// most of them have not moved.
        /// </summary>
        private const Int32 IN_STEP = COUNT;

        private static readonly ConditionalWeakTable<Double[,], Double[]?[]> Layers =
            new ConditionalWeakTable<Double[,], Double[]?[]>();

        /// <summary>
        /// The samples for one cell of one remaining-depth array, created
        /// level with the cell value and brought back in step when another step
        /// of the planner changed the cell value directly.
        /// </summary>
        /// <param name="remaining">Remaining depth array (one per side: cut or fill).</param>
        /// <param name="by">Row.</param>
        /// <param name="bx">Column.</param>
        /// <param name="width">Grid width.</param>
        /// <returns>The cell's samples, mean equal to the cell value.</returns>
        internal static Double[] For
            (
            Double[,] remaining,
            Int32 by,
            Int32 bx,
            Int32 width
            )
        {
            Double[]?[] Layer = Layers.GetValue(
                remaining,
                Key => new Double[]?[Key.GetLength(0) * Key.GetLength(1)]);
            Int32 Index = (by * remaining.GetLength(1)) + bx;
            _ = width;
            Double[]? Samples = Layer[Index];
            Double Cell = Math.Max(0.0, remaining[by, bx]);
            if (Samples == null)
            {
                Samples = new Double[COUNT + 1];
                Array.Fill(Samples, Cell);
                Layer[Index] = Samples;
                return Samples;
            }

            if (System.Threading.Volatile.Read(ref Samples[IN_STEP]) == Cell)
            {
                return Samples;
            }

            // Mouths are probed in parallel. One of them brings the cell up to date.
            lock (Samples)
            {
                Restore(remaining, Index, Samples, Cell);
                Sync(Samples, Cell);
                System.Threading.Volatile.Write(ref Samples[IN_STEP], Cell);
            }

            return Samples;
        }

        private static readonly ConditionalWeakTable<Double[,], Double[]?[]> Takes =
            new ConditionalWeakTable<Double[,], Double[]?[]>();

        /// <summary>Notes what the latest ribbon took from each sample of a cell.</summary>
        /// <param name="remaining">Remaining depth array.</param>
        /// <param name="by">Row.</param>
        /// <param name="bx">Column.</param>
        /// <param name="take">Depth taken from each sample, before the bowl limit.</param>
        /// <param name="scale">Share of that take the bowl had room for.</param>
        /// <param name="first">True on this ribbon's first payment from the cell.</param>
        internal static void NoteTake
            (
            Double[,] remaining,
            Int32 by,
            Int32 bx,
            Double[] take,
            Double scale,
            Boolean first
            )
        {
            Double[]?[] Layer = Takes.GetValue(
                remaining,
                Key => new Double[]?[Key.GetLength(0) * Key.GetLength(1)]);
            Int32 Index = (by * remaining.GetLength(1)) + bx;
            Double[] Held = Layer[Index] ??= new Double[COUNT];
            if (Layers.TryGetValue(remaining, out Double[]?[]? Ground) && (Ground[Index] != null))
            {
                Ground[Index]![IN_STEP] = Double.NaN;
            }

            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                Held[Sample] = (first ? 0.0 : Held[Sample]) + (take[Sample] * scale);
            }
        }

        /// <summary>
        /// A cell that got deeper again had a ribbon refunded. The dirt goes
        /// back on the samples that ribbon took it from, not across the cell.
        /// </summary>
        private static void Restore
            (
            Double[,] remaining,
            Int32 index,
            Double[] samples,
            Double cell
            )
        {
            if (!Takes.TryGetValue(remaining, out Double[]?[]? Layer) || (Layer[index] == null))
            {
                return;
            }

            Double[] Held = Layer[index]!;
            Double Mean = 0.0;
            Double Total = 0.0;
            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                Mean += samples[Sample];
                Total += Held[Sample];
            }

            Double Back = cell - (Mean / COUNT);
            Total /= COUNT;
            if ((Back <= SYNC_TOLERANCE_M) || (Total <= SYNC_TOLERANCE_M))
            {
                return;
            }

            Double Share = Math.Min(1.0, Back / Total);
            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                Double Return = Held[Sample] * Share;
                samples[Sample] += Return;
                Held[Sample] -= Return;
            }
        }

        /// <summary>
        /// Reads the shape of the ground inside each cell from the survey points.
        /// </summary>
        /// <param name="points">Survey points.</param>
        /// <param name="grid">The grid averaged from them.</param>
        /// <returns>Offsets from the cell average, one list for each cell that has points.</returns>
        internal static Single[,][] OffsetsFrom
            (
            List<AgdPoint> points,
            Grid grid
            )
        {
            List<(Double X, Double Y, Double Delta)>?[,] Bins =
                new List<(Double X, Double Y, Double Delta)>?[grid.Height, grid.Width];
            foreach (AgdPoint Point in points)
            {
                Double X = (Point.Easting - grid.MinX) / grid.GridSizeM;
                Double Y = (Point.Northing - grid.MinY) / grid.GridSizeM;
                Int32 Bx = Math.Max(0, Math.Min(grid.Width - 1, (Int32)Math.Floor(X)));
                Int32 By = Math.Max(0, Math.Min(grid.Height - 1, (Int32)Math.Floor(Y)));
                (Bins[By, Bx] ??= new List<(Double X, Double Y, Double Delta)>()).Add(
                    ((X - Bx) * SIDE, (Y - By) * SIDE, Point.Existing - Point.Proposed));
            }

            Single[,][] Offsets = new Single[grid.Height, grid.Width][];
            for (Int32 By = 0; By < grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < grid.Width; Bx += 1)
                {
                    List<(Double X, Double Y, Double Delta)>? Here = Bins[By, Bx];
                    if (!grid.Valid[By, Bx] || (Here == null) || (Here.Count < 2))
                    {
                        continue;
                    }

                    Single[] Cell = new Single[COUNT];
                    Double Total = 0.0;
                    for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
                    {
                        // The nearest shot is the ground there. Shots are closer together than cells.
                        Double Sx = (Sample % SIDE) + 0.5;
                        Double Sy = (Sample / SIDE) + 0.5;
                        Double Best = Double.MaxValue;
                        foreach ((Double X, Double Y, Double Delta) Shot in Here)
                        {
                            Double Sq = ((Shot.X - Sx) * (Shot.X - Sx)) + ((Shot.Y - Sy) * (Shot.Y - Sy));
                            if (Sq < Best)
                            {
                                Best = Sq;
                                Cell[Sample] = (Single)Shot.Delta;
                            }
                        }

                        Total += Cell[Sample];
                    }

                    Double Mean = Total / COUNT;
                    for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
                    {
                        Cell[Sample] = (Single)(Cell[Sample] - Mean);
                    }

                    Offsets[By, Bx] = Cell;
                }
            }

            return Offsets;
        }

        /// <summary>
        /// Starts the samples of a depth layer from the surveyed ground instead of a flat cell.
        /// The cell average does not change, so neither does any volume.
        /// </summary>
        /// <param name="remaining">Depth layer, one average for each cell.</param>
        /// <param name="grid">Grid the layer belongs to.</param>
        /// <param name="sign">1 for a cut layer, -1 for a fill layer.</param>
        internal static void Start
            (
            Double[,] remaining,
            Grid grid,
            Double sign
            )
        {
            if (grid.GroundOffsets == null)
            {
                return;
            }

            Int32 Width = remaining.GetLength(1);
            for (Int32 By = 0; By < remaining.GetLength(0); By += 1)
            {
                for (Int32 Bx = 0; Bx < Width; Bx += 1)
                {
                    Double Cell = remaining[By, Bx];
                    Single[]? Offset = grid.GroundOffsets[By, Bx];
                    if ((Cell <= 0.0) || (Offset == null))
                    {
                        continue;
                    }

                    Double[] Samples = For(remaining, By, Bx, Width);
                    Samples[IN_STEP] = Double.NaN;
                    for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
                    {
                        Samples[Sample] = Math.Max(0.0, Cell + (sign * Offset[Sample]));
                    }

                    Sync(Samples, Cell);
                }
            }
        }

        /// <summary>
        /// Where in a cell (cell coordinates) the remaining work is: the centre
        /// of the samples holding at least half the cell's deepest remainder.
        /// The cell centre when the cell has not been partly worked.
        /// </summary>
        internal static (Double X, Double Y) SeedPoint
            (
            Double[,] remaining,
            Int32 by,
            Int32 bx
            )
        {
            (Double X, Double Y) Centre = (bx + 0.5, by + 0.5);
            if (!Layers.TryGetValue(remaining, out Double[]?[]? Layer))
            {
                return Centre;
            }

            Double[]? Samples = Layer[(by * remaining.GetLength(1)) + bx];
            if (Samples == null)
            {
                return Centre;
            }

            lock (Samples)
            {
                Restore(remaining, (by * remaining.GetLength(1)) + bx, Samples, remaining[by, bx]);
                Sync(Samples, remaining[by, bx]);
                Samples[IN_STEP] = Double.NaN;
            }

            Double Peak = 0.0;
            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                if (Samples[Sample] > Peak) Peak = Samples[Sample];
            }

            if (Peak <= 0.0)
            {
                return Centre;
            }

            Double Sx = 0.0;
            Double Sy = 0.0;
            Int32 N = 0;
            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                if (Samples[Sample] < Peak * 0.5) continue;
                Sx += ((Sample % SIDE) + 0.5) / SIDE;
                Sy += ((Sample / SIDE) + 0.5) / SIDE;
                N += 1;
            }

            return N == 0 ? Centre : (bx + (Sx / N), by + (Sy / N));
        }

        /// <summary>
        /// The deepest remaining sample of a cell, or the cell value when the
        /// cell has no samples yet (it has never been partly worked).
        /// </summary>
        /// <param name="remaining">Remaining depth array.</param>
        /// <param name="by">Row.</param>
        /// <param name="bx">Column.</param>
        /// <returns>Largest remaining depth anywhere in the cell.</returns>
        internal static Double Peak
            (
            Double[,] remaining,
            Int32 by,
            Int32 bx
            )
        {
            Double Cell = remaining[by, bx];
            if (!Layers.TryGetValue(remaining, out Double[]?[]? Layer))
            {
                return Cell;
            }

            Double[]? Samples = Layer[(by * remaining.GetLength(1)) + bx];
            if (Samples == null)
            {
                return Cell;
            }

            lock (Samples)
            {
                Restore(remaining, (by * remaining.GetLength(1)) + bx, Samples, Cell);
                Sync(Samples, Cell);
                Samples[IN_STEP] = Double.NaN;
            }

            Double Max = 0.0;
            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                if (Samples[Sample] > Max) Max = Samples[Sample];
            }

            return Max;
        }

        /// <summary>
        /// Brings the samples back to a mean equal to the cell value. A change
        /// made elsewhere to the whole cell keeps the shape of what is left:
        /// the samples are scaled, so a finished half stays finished.
        /// </summary>
        /// <param name="samples">The cell's samples.</param>
        /// <param name="cell">The cell value they must average to.</param>
        internal static void Sync
            (
            Double[] samples,
            Double cell
            )
        {
            if (cell < 0.0)
            {
                cell = 0.0;
            }

            Double Sum = 0.0;
            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                Sum += samples[Sample];
            }

            Double Mean = Sum / COUNT;
            if (Math.Abs(Mean - cell) <= SYNC_TOLERANCE_M)
            {
                return;
            }

            if (Mean > SYNC_TOLERANCE_M)
            {
                Double Factor = cell / Mean;
                for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
                {
                    samples[Sample] *= Factor;
                }

                return;
            }

            for (Int32 Sample = 0; Sample < COUNT; Sample += 1)
            {
                samples[Sample] = cell;
            }
        }
    }
}

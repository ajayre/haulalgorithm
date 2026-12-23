using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace HaulBuilder
{
    static public partial class FlowRibbonSearch
    {
        /// <summary>Soil the search walk looks for, as a multiple of the bowl.</summary>
        private const Double WALK_QUOTA = 1.10;

        /// <summary>
        /// What each mouth held the last time it was probed. A load changes the ground
        /// in one place, so only the mouths whose strip crosses that place are probed again.
        /// </summary>
        private sealed class ProbeMemory
        {
            private const Int32 TILE = 4;

            /// <summary>Cells past the last soil that a probe may still have read.</summary>
            private const Int32 PAD = 6;

            /// <summary>Depths this close are the same ground.</summary>
            private const Double SAME_DEPTH_M = 1e-7;

            /// <summary>Cells the fill centre may drift before a walk that steers by it is stale.</summary>
            private const Double DRIFT_CELLS = 2.0;

            private struct Entry
            {
                public Double Volume;

                public Int32 Tick;

                public Int32 X0;

                public Int32 Y0;

                public Int32 X1;

                public Int32 Y1;
            }

            private static readonly ConditionalWeakTable<Double[,], ProbeMemory> All =
                new ConditionalWeakTable<Double[,], ProbeMemory>();

            [ThreadStatic]
            private static (Int32 X0, Int32 Y0, Int32 X1, Int32 Y1) Reach;

            private readonly Double[,] Seen;

            private readonly Int32[,] Changed;

            private readonly Entry[,] Known;

            private Int32 Tick = 1;

            private Double Slack = Double.NaN;

            private (Double X, Double Y) Centre;

            private ProbeMemory(Double[,] Remaining)
            {
                Seen = (Double[,])Remaining.Clone();
                Int32 Rows = Remaining.GetLength(0);
                Int32 Cols = Remaining.GetLength(1);
                Changed = new Int32[(Rows / TILE) + 1, (Cols / TILE) + 1];
                Known = new Entry[Rows, Cols];
            }

            /// <summary>The memory of one depth array, brought up to date with it.</summary>
            public static ProbeMemory For(Double[,] Remaining, Double FlowSlack, (Double X, Double Y) Fill)
            {
                ProbeMemory Memory = All.GetValue(Remaining, Key => new ProbeMemory(Key));
                Memory.Tick += 1;
                Double Dx = Fill.X - Memory.Centre.X;
                Double Dy = Fill.Y - Memory.Centre.Y;
                if ((FlowSlack != Memory.Slack) || (((Dx * Dx) + (Dy * Dy)) > (DRIFT_CELLS * DRIFT_CELLS)))
                {
                    Array.Clear(Memory.Known);
                    Memory.Slack = FlowSlack;
                    Memory.Centre = Fill;
                }

                Int32 Rows = Remaining.GetLength(0);
                Int32 Cols = Remaining.GetLength(1);
                for (Int32 By = 0; By < Rows; By += 1)
                {
                    for (Int32 Bx = 0; Bx < Cols; Bx += 1)
                    {
                        // A lane that was tried and put back leaves the last digit different.
                        if (Math.Abs(Remaining[By, Bx] - Memory.Seen[By, Bx]) < SAME_DEPTH_M) continue;
                        Memory.Seen[By, Bx] = Remaining[By, Bx];
                        Memory.Changed[By / TILE, Bx / TILE] = Memory.Tick;
                    }
                }

                return Memory;
            }

            /// <summary>Notes the ground the current probe took soil from.</summary>
            public static void NoteReach(HashSet<(Int32 Bx, Int32 By)> Taken)
            {
                (Int32 X0, Int32 Y0, Int32 X1, Int32 Y1) Box = (Int32.MaxValue, Int32.MaxValue, Int32.MinValue, Int32.MinValue);
                foreach ((Int32 Bx, Int32 By) Cell in Taken)
                {
                    if (Cell.Bx < Box.X0) Box.X0 = Cell.Bx;
                    if (Cell.By < Box.Y0) Box.Y0 = Cell.By;
                    if (Cell.Bx > Box.X1) Box.X1 = Cell.Bx;
                    if (Cell.By > Box.Y1) Box.Y1 = Cell.By;
                }

                Reach = Box;
            }

            private Boolean Fresh(in Entry Entry)
            {
                if (Entry.Tick == 0) return false;
                Int32 Ty1 = Math.Min(Changed.GetLength(0) - 1, Entry.Y1 / TILE);
                Int32 Tx1 = Math.Min(Changed.GetLength(1) - 1, Entry.X1 / TILE);
                for (Int32 Ty = Entry.Y0 / TILE; Ty <= Ty1; Ty += 1)
                {
                    for (Int32 Tx = Entry.X0 / TILE; Tx <= Tx1; Tx += 1)
                    {
                        if (Changed[Ty, Tx] > Entry.Tick) return false;
                    }
                }

                return true;
            }

            /// <summary>Probes a wave of mouths, reusing every answer whose ground has not changed.</summary>
            public void Probe
                (
                MouthCandidate[] Mouths,
                Double[] Volume,
                Int32 Start,
                Int32 Count,
                Double[,] CutLeft,
                Double CutBcyPerDepthM,
                Double MaximumLoadBcy,
                Double MaxDepthM,
                Double BladeWidthM,
                Double[,] Fx,
                Double[,] Fy,
                Grid Grid,
                ObstacleField Obstacles,
                (Double X, Double Y) Fill,
                Boolean[,] FieldEdge,
                Double MinimumRadiusM,
                Double FlowSlack
                )
            {
                List<Int32> Stale = new List<Int32>();
                for (Int32 Index = Start; Index < Start + Count; Index += 1)
                {
                    ref Entry Was = ref Known[Mouths[Index].By, Mouths[Index].Bx];
                    if (Fresh(in Was))
                    {
                        Volume[Index] = Was.Volume;
                    }
                    else
                    {
                        Stale.Add(Index);
                    }
                }

                void One(Int32 Which)
                {
                    Int32 Index = Stale[Which];
                    MouthCandidate Mouth = Mouths[Index];
                    Volume[Index] = ProbeUpstream(
                        (Mouth.Bx, Mouth.By), CutLeft, CutBcyPerDepthM, MaximumLoadBcy, MaxDepthM, BladeWidthM,
                        Fx, Fy, Grid, Obstacles, Fill, FieldEdge, MinimumRadiusM, FlowSlack);
                    (Int32 X0, Int32 Y0, Int32 X1, Int32 Y1) = Reach;
                    Known[Mouth.By, Mouth.Bx] = new Entry
                    {
                        Volume = Volume[Index],
                        Tick = Tick,
                        X0 = Math.Max(0, Math.Min(X0, Mouth.Bx) - PAD),
                        Y0 = Math.Max(0, Math.Min(Y0, Mouth.By) - PAD),
                        X1 = Math.Max(X1, Mouth.Bx) + PAD,
                        Y1 = Math.Max(Y1, Mouth.By) + PAD,
                    };
                }

                if (Stale.Count < 8)
                {
                    for (Int32 Which = 0; Which < Stale.Count; Which += 1) One(Which);
                    return;
                }

                System.Threading.Tasks.Parallel.For(0, Stale.Count, One);
            }
        }
    }
}
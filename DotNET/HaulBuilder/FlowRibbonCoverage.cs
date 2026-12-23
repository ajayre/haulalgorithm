using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    static public partial class FlowRibbonSearch
    {
        /// <summary>
        /// Swept share of one pass. Overlapping steps of the same pass accumulate
        /// on one sample mask per cell, so a cell the blade crosses in several
        /// steps is credited once for the union. The credited depth is the pass
        /// depth times that share. The cell mean drops by the same amount.
        /// </summary>
        private sealed class PassSweep
        {
            /// <summary>Blade samples along one side of a cell. They are the ground samples, so each one is tested once.</summary>
            private const Int32 SWEEP_SAMPLES = GroundSamples.SIDE;

            /// <summary>Bits in one cell mask. <see cref="SWEEP_SAMPLES"/> squared.</summary>
            private const Int32 BIT_COUNT = SWEEP_SAMPLES * SWEEP_SAMPLES;

            /// <summary>Words in one mask. 32 by 32 samples is 16 words.</summary>
            private const Int32 WORD_COUNT = BIT_COUNT / 64;

            /// <summary>Samples already under the blade for one cell on this pass.</summary>
            private sealed class Mask
            {
                /// <summary>Bit per sample. Set when that sample has been under the blade.</summary>
                public readonly UInt64[] Words = new UInt64[WORD_COUNT];

                /// <summary>How many samples are set.</summary>
                public Int32 Hits;

                /// <summary>Index in the output or counted list. Negative until the cell is listed.</summary>
                public Int32 ListIndex = -1;

                /// <summary>Pass depth locked when the cell was first credited, in metres.</summary>
                public Double LockedDepth;

                /// <summary>Share already written onto the cell mean. The mask may run ahead when the bowl runs out.</summary>
                public Double CreditedFraction;

                /// <summary>Ground samples this pass has already cut or filled.</summary>
                public UInt64 PaidSamples;
            }

            /// <summary>
            /// True when the blade covers at least half of the mask bits that
            /// fall inside this ground sample.
            /// </summary>
            /// <param name="mask">This pass's swept bits for the cell.</param>
            /// <param name="sample">Ground sample index, row-major.</param>
            /// <returns>True when the sample is under the blade.</returns>
            private static Boolean SampleSwept
                (
                Mask mask,
                Int32 sample
                )
            {
                const Int32 PER = SWEEP_SAMPLES / GroundSamples.SIDE;
                Int32 Sx = sample % GroundSamples.SIDE;
                Int32 Sy = sample / GroundSamples.SIDE;
                Int32 Count = 0;
                for (Int32 Jy = Sy * PER; Jy < (Sy + 1) * PER; Jy += 1)
                {
                    for (Int32 Ix = Sx * PER; Ix < (Sx + 1) * PER; Ix += 1)
                    {
                        Int32 Index = (Jy * SWEEP_SAMPLES) + Ix;
                        if ((mask.Words[Index >> 6] & (1UL << (Index & 63))) != 0UL)
                        {
                            Count += 1;
                        }
                    }
                }

                return (Count * 2) >= (PER * PER);
            }

            /// <summary>Masks for cells this pass has touched.</summary>
            private readonly Dictionary<(Int32 Bx, Int32 By), Mask> Cells =
                new Dictionary<(Int32 Bx, Int32 By), Mask>();

            /// <summary>True when the credit is written onto the depth ledger. A probe only counts.</summary>
            private readonly Boolean WriteRemaining;

            /// <summary>
            /// True pays only ground beside the driven segment, as a straight blade does.
            /// False keeps the rounded reach the search uses ahead of its last step.
            /// </summary>
            public Boolean StraightEdge { get; init; }

            /// <summary>Half the diagonal of a cell, in cells.</summary>
            private const Double HALF_DIAGONAL = 0.7072;

            /// <summary>Slack at each joint, in cells, so a bend does not leave a wedge.</summary>
            private const Double JOINT_SLACK_CELLS = 0.06;

            /// <summary>True when the point is beside the segment and not past either end.</summary>
            private static Boolean Beside(Double x, Double y, Double fromX, Double fromY, Double toX, Double toY)
            {
                Double Dx = toX - fromX;
                Double Dy = toY - fromY;
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE) return false;
                Double Along = (((x - fromX) * Dx) + ((y - fromY) * Dy)) / Length;
                return (Along >= -JOINT_SLACK_CELLS) && (Along <= Length + JOINT_SLACK_CELLS);
            }

            /// <summary>Blade centre of the step being paid, in cell coordinates.</summary>
            private Double MidX;

            private Double MidY;

            /// <summary>Builds a sweep for one ribbon.</summary>
            /// <param name="writeRemaining">True writes the cell mean. False only counts volume.</param>
            public PassSweep
                (
                Boolean writeRemaining
                )
            {
                WriteRemaining = writeRemaining;
            }

            /// <summary>Swept share already accumulated for one cell. Zero when this pass has not touched it.</summary>
            /// <param name="bx">Column.</param>
            /// <param name="by">Row.</param>
            /// <returns>Fraction from 0 to 1.</returns>
            public Double Fraction
                (
                Int32 bx,
                Int32 by
                )
            {
                if (!Cells.TryGetValue((bx, by), out Mask? Found) || (Found.Hits <= 0))
                {
                    return 0.0;
                }

                return (Double)Found.Hits / BIT_COUNT;
            }

            /// <summary>
            /// Credits every cell this blade segment sweeps.
            /// A cell already on an earlier strip of this load is left alone.
            /// A cell this pass has started keeps the same cut depth, and only
            /// the newly swept share is added.
            /// </summary>
            /// <param name="fromX">Start column, in cell coordinates.</param>
            /// <param name="fromY">Start row, in cell coordinates.</param>
            /// <param name="toX">End column, in cell coordinates.</param>
            /// <param name="toY">End row, in cell coordinates.</param>
            /// <param name="remaining">Depth still available.</param>
            /// <param name="bcyPerDepthM">Bank cubic yards per metre of depth.</param>
            /// <param name="maxDepthM">Deepest one pass may take from one cell.</param>
            /// <param name="leftBcy">Volume still allowed on this ribbon.</param>
            /// <param name="taken">Cells already on this load.</param>
            /// <param name="output">Drive-order list. Null on a probe.</param>
            /// <param name="counted">Probe volumes. Null when the walk is writing cells.</param>
            /// <param name="obstacles">Exclusion obstacles.</param>
            /// <param name="grid">Field grid.</param>
            /// <param name="bladeWidthM">Blade width in metres.</param>
            /// <param name="preferStart">True lists the cell under <paramref name="fromX"/> first, so the seed stays at the head of the ribbon.</param>
            /// <returns>True when any credited volume was added.</returns>
            public Boolean Credit
                (
                Double fromX,
                Double fromY,
                Double toX,
                Double toY,
                Double[,] remaining,
                Double bcyPerDepthM,
                Double maxDepthM,
                ref Double leftBcy,
                HashSet<(Int32 Bx, Int32 By)> taken,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? output,
                List<((Int32 Bx, Int32 By) Cell, Double Bcy)>? counted,
                ObstacleField obstacles,
                Grid grid,
                Double bladeWidthM,
                Boolean preferStart
                )
            {
                if (grid.GridSizeM <= Constants.STRICT_NUMERIC_COMPARISON_TOLERANCE)
                {
                    return false;
                }

                Double Half = (bladeWidthM / grid.GridSizeM) * 0.5;
                if (Half <= 0.0)
                {
                    return false;
                }

                MidX = (fromX + toX) * 0.5;
                MidY = (fromY + toY) * 0.5;
                Double Pad = Half + 1.0;
                Int32 X0 = (Int32)Math.Floor(Math.Min(fromX, toX) - Pad);
                Int32 X1 = (Int32)Math.Floor(Math.Max(fromX, toX) + Pad);
                Int32 Y0 = (Int32)Math.Floor(Math.Min(fromY, toY) - Pad);
                Int32 Y1 = (Int32)Math.Floor(Math.Max(fromY, toY) + Pad);
                X0 = Math.Max(0, X0);
                Y0 = Math.Max(0, Y0);
                X1 = Math.Min(grid.Width - 1, X1);
                Y1 = Math.Min(grid.Height - 1, Y1);
                Boolean Gained = false;
                // The seed is the cell under the start. Listing it first keeps
                // the ribbon's opening cell at index 0, which the corner trim expects.
                if (preferStart)
                {
                    Int32 SeedX = (Int32)Math.Floor(fromX);
                    Int32 SeedY = (Int32)Math.Floor(fromY);
                    if (PayCell(
                        SeedX, SeedY, fromX, fromY, toX, toY, Half,
                        remaining, bcyPerDepthM, maxDepthM, ref leftBcy,
                        taken, output, counted, obstacles, grid))
                    {
                        Gained = true;
                    }
                }

                for (Int32 By = Y0; By <= Y1; By += 1)
                {
                    for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                    {
                        if (preferStart
                            && (Bx == (Int32)Math.Floor(fromX))
                            && (By == (Int32)Math.Floor(fromY)))
                        {
                            continue;
                        }

                        if (PayCell(
                            Bx, By, fromX, fromY, toX, toY, Half,
                            remaining, bcyPerDepthM, maxDepthM, ref leftBcy,
                            taken, output, counted, obstacles, grid))
                        {
                            Gained = true;
                        }
                    }
                }

                return Gained;
            }

            /// <summary>
            /// Credits one cell for a share that was measured elsewhere.
            /// Used when a corner join has no segment of its own and can only
            /// take the share this pass has already swept.
            /// </summary>
            /// <param name="bx">Column.</param>
            /// <param name="by">Row.</param>
            /// <param name="fraction">Swept share, from 0 to 1.</param>
            /// <param name="remaining">Depth still available.</param>
            /// <param name="bcyPerDepthM">Bank cubic yards per metre of depth.</param>
            /// <param name="maxDepthM">Deepest one pass may take from one cell.</param>
            /// <param name="leftBcy">Volume still allowed on this ribbon.</param>
            /// <param name="taken">Cells already on this load.</param>
            /// <param name="output">Drive-order list. Null on a probe.</param>
            /// <param name="counted">Probe volumes. Null when the walk is writing cells.</param>
            /// <param name="obstacles">Exclusion obstacles.</param>
            /// <param name="grid">Field grid.</param>
            /// <returns>True when the cell was credited.</returns>
            public Boolean CreditShare
                (
                Int32 bx,
                Int32 by,
                Double fraction,
                Double[,] remaining,
                Double bcyPerDepthM,
                Double maxDepthM,
                ref Double leftBcy,
                HashSet<(Int32 Bx, Int32 By)> taken,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? output,
                List<((Int32 Bx, Int32 By) Cell, Double Bcy)>? counted,
                ObstacleField obstacles,
                Grid grid
                )
            {
                if (fraction < MIN_CREDIT_FRACTION)
                {
                    return false;
                }

                if ((bx < 0) || (by < 0) || (bx >= grid.Width) || (by >= grid.Height))
                {
                    return false;
                }

                if (!grid.Valid[by, bx])
                {
                    return false;
                }

                if (InsideObstacle(grid, obstacles, bx, by))
                {
                    return false;
                }

                // Already written by the walk. A second full credit would double the yards.
                if (taken.Contains((bx, by)) && !Cells.ContainsKey((bx, by)))
                {
                    return false;
                }

                if (!Cells.TryGetValue((bx, by), out Mask? Found))
                {
                    Found = new Mask();
                    Cells[(bx, by)] = Found;
                }

                if (Found.ListIndex >= 0)
                {
                    return false;
                }

                MidX = bx + 0.5;
                MidY = by + 0.5;
                Int32 Wanted = (Int32)Math.Round(fraction * BIT_COUNT);
                if (Wanted < 1)
                {
                    Wanted = 1;
                }

                if (Wanted > BIT_COUNT)
                {
                    Wanted = BIT_COUNT;
                }

                // The bits stand in for a share we did not sample here.
                // Later segments of this pass still add only the samples they newly cover.
                while (Found.Hits < Wanted)
                {
                    Int32 Word = Found.Hits >> 6;
                    Int32 Bit = Found.Hits & 63;
                    Found.Words[Word] |= 1UL << Bit;
                    Found.Hits += 1;
                }

                return Pay(Found, bx, by, remaining, bcyPerDepthM, maxDepthM, ref leftBcy, taken, output, counted, grid);
            }

            /// <summary>Marks one cell for this segment and credits the new share once it clears the sliver.</summary>
            /// <returns>True when volume was added.</returns>
            private Boolean PayCell
                (
                Int32 bx,
                Int32 by,
                Double fromX,
                Double fromY,
                Double toX,
                Double toY,
                Double half,
                Double[,] remaining,
                Double bcyPerDepthM,
                Double maxDepthM,
                ref Double leftBcy,
                HashSet<(Int32 Bx, Int32 By)> taken,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? output,
                List<((Int32 Bx, Int32 By) Cell, Double Bcy)>? counted,
                ObstacleField obstacles,
                Grid grid
                )
            {
                if ((bx < 0) || (by < 0) || (bx >= grid.Width) || (by >= grid.Height))
                {
                    return false;
                }

                if (!grid.Valid[by, bx])
                {
                    return false;
                }

                if (InsideObstacle(grid, obstacles, bx, by))
                {
                    return false;
                }

                Boolean Known = Cells.TryGetValue((bx, by), out Mask? Found);
                // On the load already, from an earlier strip. This pass does not cut it again.
                if (taken.Contains((bx, by)) && !Known)
                {
                    return false;
                }

                Double HalfSq = half * half;
                if (!Known)
                {
                    if (DistanceSqSegmentToSquare(fromX, fromY, toX, toY, bx, by, bx + 1.0, by + 1.0) > HalfSq)
                    {
                        return false;
                    }

                    Found = new Mask();
                }

                Int32 Gained = Mark(Found!, fromX, fromY, toX, toY, bx, by, HalfSq);
                if (Known && (Gained == 0))
                {
                    return false;
                }

                if (Found!.Hits <= 0)
                {
                    return false;
                }

                if (!Known)
                {
                    Cells[(bx, by)] = Found;
                }

                return Pay(Found, bx, by, remaining, bcyPerDepthM, maxDepthM, ref leftBcy, taken, output, counted, grid);
            }

            /// <summary>
            /// Writes depth times the unpaid share. The depth is capped the same
            /// way a whole cell used to be: by what the cell still holds, by the
            /// pass depth, and by the bowl. The share scales that depth.
            /// </summary>
            /// <returns>True when volume was added.</returns>
            private Boolean Pay
                (
                Mask mask,
                Int32 bx,
                Int32 by,
                Double[,] remaining,
                Double bcyPerDepthM,
                Double maxDepthM,
                ref Double leftBcy,
                HashSet<(Int32 Bx, Int32 By)> taken,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? output,
                List<((Int32 Bx, Int32 By) Cell, Double Bcy)>? counted,
                Grid grid
                )
            {
                Double Covered = (Double)mask.Hits / BIT_COUNT;
                // A sliver is not a cell. The samples stay, so a later step of
                // this same pass can push the share over the line and credit it.
                if (Covered < MIN_CREDIT_FRACTION)
                {
                    return false;
                }

                if ((by < 0) || (bx < 0) || (by >= remaining.GetLength(0)) || (bx >= remaining.GetLength(1)))
                {
                    return false;
                }

                Double Have = remaining[by, bx];
                if (Have <= DEPTH_TOLERANCE_M)
                {
                    return false;
                }

                // The blade meets the ground that is still standing, not the cell's average.
                // A strip left at full height is cut at full depth, however narrow it is.
                Double[] Ground = GroundSamples.For(remaining, by, bx, grid.Width);
                Double Standing = 0.0;
                for (Int32 Sample = 0; Sample < GroundSamples.COUNT; Sample += 1)
                {
                    Standing = Math.Max(Standing, Ground[Sample]);
                }

                if (GradeWork.Reject(by, bx, Standing))
                {
                    return false;
                }

                if (mask.ListIndex < 0)
                {
                    // The pass depth for this cell, locked once per pass.
                    mask.LockedDepth = Math.Min(Standing, PassDepthCap(Standing, maxDepthM));
                }

                Double Cap = mask.LockedDepth;
                if (Cap <= DEPTH_TOLERANCE_M)
                {
                    return false;
                }

                // The ground under the cell is kept as GroundSamples.SIDE x SIDE
                // samples. The blade takes each sample it actually sweeps down by
                // up to the pass depth; a sample already at target gives nothing.
                // Half a cell cut is half the samples cut, not the whole cell
                // lowered by half.
                Double[] Take = new Double[GroundSamples.COUNT];
                Double Sum = 0.0;
                UInt64 NewlyPaid = 0UL;
                for (Int32 Sample = 0; Sample < GroundSamples.COUNT; Sample += 1)
                {
                    UInt64 Flag = 1UL << Sample;
                    if ((mask.PaidSamples & Flag) != 0UL)
                    {
                        continue;
                    }

                    if (!SampleSwept(mask, Sample))
                    {
                        continue;
                    }

                    Double Here = Math.Min(Ground[Sample], Cap);
                    if (Here <= 0.0)
                    {
                        continue;
                    }

                    Take[Sample] = Here;
                    Sum += Here;
                    NewlyPaid |= Flag;
                }

                Double Credited = Sum / GroundSamples.COUNT;
                if (Credited > Have)
                {
                    Credited = Have;
                }

                Double Bcy = Credited * bcyPerDepthM;
                Double Scale = 1.0;
                if (Bcy > leftBcy)
                {
                    Scale = (Credited > 0.0) ? (leftBcy / bcyPerDepthM) / Credited : 0.0;
                    Credited = leftBcy / bcyPerDepthM;
                    Bcy = leftBcy;
                }

                if (Credited <= DEPTH_TOLERANCE_M)
                {
                    return false;
                }

                if (mask.ListIndex < 0)
                {
                    if (output != null)
                    {
                        mask.ListIndex = output.Count;
                        output.Add(((bx, by), Credited));
                    }
                    else if (counted != null)
                    {
                        mask.ListIndex = counted.Count;
                        counted.Add(((bx, by), Bcy));
                    }
                    else
                    {
                        mask.ListIndex = 0;
                    }
                }
                else if (output != null)
                {
                    ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = output[mask.ListIndex];
                    output[mask.ListIndex] = (Entry.Cell, Entry.DepthM + Credited);
                }
                else if (counted != null)
                {
                    ((Int32 Bx, Int32 By) Cell, Double Bcy) Entry = counted[mask.ListIndex];
                    counted[mask.ListIndex] = (Entry.Cell, Entry.Bcy + Bcy);
                }

                if (WriteRemaining)
                {
                    for (Int32 Sample = 0; Sample < GroundSamples.COUNT; Sample += 1)
                    {
                        if (Take[Sample] > 0.0)
                        {
                            Ground[Sample] = Math.Max(0.0, Ground[Sample] - (Take[Sample] * Scale));
                        }
                    }

                    // Kept so an abandoned lane puts the dirt back where it came from.
                    GroundSamples.NoteTake(remaining, by, bx, Take, Scale, mask.PaidSamples == 0UL);
                    WalkPath.Note(remaining, (bx, by), MidX, MidY, Credited, mask.PaidSamples == 0UL);
                    remaining[by, bx] = Have - Credited;
                    // Inside the finish band the remainder is done, not the next pass.
                    GradeWork.DropFinished(remaining, by, bx);
                    GroundSamples.Sync(Ground, remaining[by, bx]);
                }

                leftBcy -= Bcy;
                taken.Add((bx, by));
                // A part payment when the bowl ran out still marks those samples:
                // this pass has been over them.
                mask.PaidSamples |= NewlyPaid;
                mask.CreditedFraction = Covered;
                _ = grid;
                return true;
            }

            /// <summary>Sets the samples of one cell that lie under the segment. Returns how many were newly set.</summary>
            private Int32 Mark
                (
                Mask mask,
                Double fromX,
                Double fromY,
                Double toX,
                Double toY,
                Int32 bx,
                Int32 by,
                Double halfSq
                )
            {
                if (mask.Hits >= BIT_COUNT)
                {
                    return 0;
                }

                // A cell the blade has left behind cannot gain a sample.
                Double Reach = Math.Sqrt(halfSq) + HALF_DIAGONAL;
                if (DistanceSqPointToSegment(bx + 0.5, by + 0.5, fromX, fromY, toX, toY) > (Reach * Reach))
                {
                    return 0;
                }

                // The stadium is convex. Corners inside means the whole square is inside.
                if (!StraightEdge && SquareInside(fromX, fromY, toX, toY, bx, by, halfSq))
                {
                    Int32 Fresh = BIT_COUNT - mask.Hits;
                    for (Int32 Word = 0; Word < WORD_COUNT; Word += 1)
                    {
                        mask.Words[Word] = UInt64.MaxValue;
                    }

                    mask.Hits = BIT_COUNT;
                    return Fresh;
                }

                Int32 Added = 0;
                Int32 Index = 0;
                for (Int32 Jy = 0; Jy < SWEEP_SAMPLES; Jy += 1)
                {
                    Double Y = by + ((Jy + 0.5) / SWEEP_SAMPLES);
                    for (Int32 Ix = 0; Ix < SWEEP_SAMPLES; Ix += 1)
                    {
                        Int32 Word = Index >> 6;
                        Int32 Bit = Index & 63;
                        UInt64 Flag = 1UL << Bit;
                        Index += 1;
                        if ((mask.Words[Word] & Flag) != 0)
                        {
                            continue;
                        }

                        Double X = bx + ((Ix + 0.5) / SWEEP_SAMPLES);
                        if (DistanceSqPointToSegment(X, Y, fromX, fromY, toX, toY) > halfSq)
                        {
                            continue;
                        }

                        if (StraightEdge && !Beside(X, Y, fromX, fromY, toX, toY))
                        {
                            continue;
                        }

                        mask.Words[Word] |= Flag;
                        mask.Hits += 1;
                        Added += 1;
                    }
                }

                return Added;
            }

        }

        /// <summary>True when every corner of the cell square lies under the blade.</summary>
        /// <param name="fromX">Start column, in cell coordinates.</param>
        /// <param name="fromY">Start row, in cell coordinates.</param>
        /// <param name="toX">End column, in cell coordinates.</param>
        /// <param name="toY">End row, in cell coordinates.</param>
        /// <param name="bx">Cell column.</param>
        /// <param name="by">Cell row.</param>
        /// <param name="halfSq">Squared blade half-width in cells.</param>
        /// <returns>True when the square is covered.</returns>
        private static Boolean SquareInside
            (
            Double fromX,
            Double fromY,
            Double toX,
            Double toY,
            Int32 bx,
            Int32 by,
            Double halfSq
            )
        {
            // A hair of slack so a corner that lands on the blade edge
            // still counts as inside. The samples sit in from that edge.
            Double Limit = halfSq + 1e-8;
            if (DistanceSqPointToSegment(bx, by, fromX, fromY, toX, toY) > Limit) return false;
            if (DistanceSqPointToSegment(bx + 1.0, by, fromX, fromY, toX, toY) > Limit) return false;
            if (DistanceSqPointToSegment(bx, by + 1.0, fromX, fromY, toX, toY) > Limit) return false;
            if (DistanceSqPointToSegment(bx + 1.0, by + 1.0, fromX, fromY, toX, toY) > Limit) return false;
            return true;
        }

        /// <summary>
        /// Share of one cell under one blade segment, from 0 to 1.
        /// A cell the segment cannot reach is 0. A cell whose corners are all
        /// under the blade is 1. Anything between is a full sample grid.
        /// </summary>
        /// <param name="fromX">Start column, in cell coordinates.</param>
        /// <param name="fromY">Start row, in cell coordinates.</param>
        /// <param name="toX">End column, in cell coordinates.</param>
        /// <param name="toY">End row, in cell coordinates.</param>
        /// <param name="bx">Cell column.</param>
        /// <param name="by">Cell row.</param>
        /// <param name="half">Blade half-width in cells.</param>
        /// <returns>Covered fraction from 0 to 1.</returns>
        private static Double SegmentFraction
            (
            Double fromX,
            Double fromY,
            Double toX,
            Double toY,
            Int32 bx,
            Int32 by,
            Double half
            )
        {
            Double HalfSq = half * half;
            if (DistanceSqSegmentToSquare(fromX, fromY, toX, toY, bx, by, bx + 1.0, by + 1.0) > HalfSq)
            {
                return 0.0;
            }

                if (SquareInside(fromX, fromY, toX, toY, bx, by, HalfSq))
            {
                return 1.0;
            }

            return FullSampleFraction(fromX, fromY, toX, toY, bx, by, HalfSq);
        }

        /// <summary>Full sample share. No sample is skipped once the cell is known to be partial.</summary>
        /// <param name="fromX">Start column, in cell coordinates.</param>
        /// <param name="fromY">Start row, in cell coordinates.</param>
        /// <param name="toX">End column, in cell coordinates.</param>
        /// <param name="toY">End row, in cell coordinates.</param>
        /// <param name="bx">Cell column.</param>
        /// <param name="by">Cell row.</param>
        /// <param name="halfSq">Squared blade half-width in cells.</param>
        /// <returns>Covered fraction from 0 to 1.</returns>
        private static Double FullSampleFraction
            (
            Double fromX,
            Double fromY,
            Double toX,
            Double toY,
            Int32 bx,
            Int32 by,
            Double halfSq
            )
        {
            Int32 Hits = 0;
            Int32 Samples = COVERAGE_SAMPLES * COVERAGE_SAMPLES;
            for (Int32 Jy = 0; Jy < COVERAGE_SAMPLES; Jy += 1)
            {
                Double Y = by + ((Jy + 0.5) / COVERAGE_SAMPLES);
                for (Int32 Ix = 0; Ix < COVERAGE_SAMPLES; Ix += 1)
                {
                    Double X = bx + ((Ix + 0.5) / COVERAGE_SAMPLES);
                    if (DistanceSqPointToSegment(X, Y, fromX, fromY, toX, toY) <= halfSq)
                    {
                        Hits += 1;
                    }
                }
            }

            return (Double)Hits / Samples;
        }

        /// <summary>
        /// Checks the inside and outside shortcuts against a full sample grid.
        /// A mismatch would credit a different share, and the ribbon would change.
        /// </summary>
        /// <returns>A description of the first cell that disagrees, or null when every case matches.</returns>
        internal static String? CoverageShortcutMismatch
            (
            )
        {
            Double[] Halves = { 0.25, 0.5, 1.0, 2.125, 4.0, 8.0 };
            (Double X, Double Y)[] Offsets =
            {
                (0.0, 0.0),
                (0.45, 0.0),
                (0.45, 0.45),
                (2.0, 0.2),
                (5.0, -3.0),
                (-1.2, 4.0),
            };
            (Double X, Double Y)[] Origins =
            {
                (10.0, 10.0),
                (10.2, 10.7),
                (3.01, 8.4),
            };
            // One missed sample is the smallest step the grid can report.
            Double Slack = (1.5 / (COVERAGE_SAMPLES * COVERAGE_SAMPLES)) + 1e-9;
            foreach (Double Half in Halves)
            {
                Int32 Pad = (Int32)Math.Ceiling(Half) + 3;
                foreach ((Double X, Double Y) Origin in Origins)
                {
                    foreach ((Double X, Double Y) Offset in Offsets)
                    {
                        Double ToX = Origin.X + Offset.X;
                        Double ToY = Origin.Y + Offset.Y;
                        Int32 X0 = (Int32)Math.Floor(Math.Min(Origin.X, ToX)) - Pad;
                        Int32 X1 = (Int32)Math.Floor(Math.Max(Origin.X, ToX)) + Pad;
                        Int32 Y0 = (Int32)Math.Floor(Math.Min(Origin.Y, ToY)) - Pad;
                        Int32 Y1 = (Int32)Math.Floor(Math.Max(Origin.Y, ToY)) + Pad;
                        for (Int32 By = Y0; By <= Y1; By += 1)
                        {
                            for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                            {
                                Double Fast = SegmentFraction(Origin.X, Origin.Y, ToX, ToY, Bx, By, Half);
                                Double Slow = FullSampleFraction(
                                    Origin.X, Origin.Y, ToX, ToY, Bx, By, Half * Half);
                                if (Math.Abs(Fast - Slow) <= Slack)
                                {
                                    continue;
                                }

                                return String.Format(
                                    System.Globalization.CultureInfo.InvariantCulture,
                                    "half={0} cell={1},{2} from={3},{4} to={5},{6} fast={7} slow={8}",
                                    Half,
                                    Bx,
                                    By,
                                    Origin.X,
                                    Origin.Y,
                                    ToX,
                                    ToY,
                                    Fast,
                                    Slow);
                            }
                        }
                    }
                }
            }

            return null;
        }
    }
}

using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// One finishing coverage with the scraper blade held at the target.
    /// Parallel lines cover the open field once. The blade takes what stands above the target,
    /// carries it in the bowl, and drops it in the lows it reaches next.
    /// </summary>
    public sealed class DragPass
    {
        /// <summary>Metres of overlap between neighbouring lines.</summary>
        private const Double OVERLAP_M = 0.3;

        /// <summary>Deepest compacted lift the blade leaves in one visit.</summary>
        private const Double SPREAD_LIFT_M = 0.10;

        /// <summary>Degrees between the headings that are tried.</summary>
        private const Int32 HEADING_STEP_DEG = 15;

        /// <summary>Depth, in metres, that is not worth recording.</summary>
        private const Double DEPTH_EPSILON_M = 1e-6;

        /// <summary>Gets the line heading, in degrees clockwise from north.</summary>
        public Double HeadingDeg { get; private set; }

        /// <summary>Gets the lines in drive order, in UTM metres.</summary>
        public IReadOnlyList<IReadOnlyList<(Double X, Double Y)>> Lines { get; private set; } =
            new List<IReadOnlyList<(Double X, Double Y)>>();

        /// <summary>Gets the distance driven, including the turns.</summary>
        public Double DistanceM { get; private set; }

        /// <summary>Gets the driving hours, on the same clock as the deterministic haul hours.</summary>
        public Double Hours { get; private set; }

        /// <summary>Gets the soil the blade moved, in bank cubic yards.</summary>
        public Double MovedBcy { get; private set; }

        /// <summary>Gets the cut and fill, as one balanced finishing pass. Null when nothing moved.</summary>
        internal Pass? Work { get; private set; }

        /// <summary>
        /// Plans the coverage that leaves the least soil outside the band.
        /// </summary>
        /// <param name="LeftM">Residual in metres. Not a number off the field. Not changed.</param>
        /// <param name="Blocked">True where the blade stays up, such as a road.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="BandM">Miss that counts as done, in metres.</param>
        /// <param name="Options">Blade, bowl, depth, turning, and speeds.</param>
        /// <returns>The coverage, or null when there is no field to cover.</returns>
        internal static DragPass? Plan
            (
            Double[,] LeftM,
            Boolean[,] Blocked,
            Grid Grid,
            Double BandM,
            HaulBuilderOptions Options
            )
        {
            DragPass? Best = null;
            Double BestLeft = Double.PositiveInfinity;
            for (Int32 Heading = 0; Heading < 180; Heading += HEADING_STEP_DEG)
            {
                List<List<(Int32 Bx, Int32 By)>> Lines = LinesFor(LeftM, Blocked, Grid, Heading, Options);
                for (Int32 Start = 0; Start < 4; Start += 1)
                {
                    List<List<(Int32 Bx, Int32 By)>> Order = Serpentine(
                        Lines,
                        LastLineFirst: (Start & 1) != 0,
                        FarEndFirst: (Start & 2) != 0);
                    DragPass Next = Drive(Order, LeftM, Grid, BandM, Options, out Double Left);
                    if ((Best == null)
                        || (Left < (BestLeft - 1e-9))
                        || ((Math.Abs(Left - BestLeft) <= 1e-9) && (Next.DistanceM < (Best.DistanceM - 1e-6))))
                    {
                        Next.HeadingDeg = Heading;
                        Best = Next;
                        BestLeft = Left;
                    }
                }
            }

            return (Best == null) || (Best.Lines.Count == 0) ? null : Best;
        }

        /// <summary>Bins the open cells into parallel lines one blade apart, less the overlap.</summary>
        private static List<List<(Int32 Bx, Int32 By)>> LinesFor
            (
            Double[,] LeftM,
            Boolean[,] Blocked,
            Grid Grid,
            Double HeadingDeg,
            HaulBuilderOptions Options
            )
        {
            Double Rad = HeadingDeg * Math.PI / Constants.DEGREES_PER_HALF_TURN;
            Double East = Math.Sin(Rad);
            Double North = Math.Cos(Rad);
            Double SpacingM = Math.Max(
                (Options.BladeWidthMm / Constants.MILLIMETERS_PER_METER) - OVERLAP_M,
                0.5);
            SortedDictionary<Int32, List<(Double Along, Int32 Bx, Int32 By)>> Bins =
                new SortedDictionary<Int32, List<(Double Along, Int32 Bx, Int32 By)>>();
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (Double.IsNaN(LeftM[By, Bx]) || Blocked[By, Bx])
                    {
                        continue;
                    }

                    Double X = (Bx + 0.5) * Grid.GridSizeM;
                    Double Y = (By + 0.5) * Grid.GridSizeM;
                    Int32 Key = (Int32)Math.Floor(((X * North) - (Y * East)) / SpacingM);
                    if (!Bins.TryGetValue(Key, out List<(Double Along, Int32 Bx, Int32 By)>? Bin))
                    {
                        Bin = new List<(Double Along, Int32 Bx, Int32 By)>();
                        Bins[Key] = Bin;
                    }

                    Bin.Add(((X * East) + (Y * North), Bx, By));
                }
            }

            List<List<(Int32 Bx, Int32 By)>> Lines = new List<List<(Int32 Bx, Int32 By)>>();
            foreach (List<(Double Along, Int32 Bx, Int32 By)> Bin in Bins.Values)
            {
                Bin.Sort();
                List<(Int32 Bx, Int32 By)> Line = new List<(Int32 Bx, Int32 By)>(Bin.Count);
                foreach ((Double Along, Int32 Bx, Int32 By) Cell in Bin)
                {
                    Line.Add((Cell.Bx, Cell.By));
                }

                Lines.Add(Line);
            }

            return Lines;
        }

        /// <summary>Alternates the direction of each line, from one of the four corners.</summary>
        private static List<List<(Int32 Bx, Int32 By)>> Serpentine
            (
            List<List<(Int32 Bx, Int32 By)>> Lines,
            Boolean LastLineFirst,
            Boolean FarEndFirst
            )
        {
            List<List<(Int32 Bx, Int32 By)>> Order = new List<List<(Int32 Bx, Int32 By)>>(Lines.Count);
            Boolean Flip = FarEndFirst;
            for (Int32 Index = 0; Index < Lines.Count; Index += 1)
            {
                List<(Int32 Bx, Int32 By)> Line = new List<(Int32 Bx, Int32 By)>(
                    Lines[LastLineFirst ? Lines.Count - 1 - Index : Index]);
                if (Flip)
                {
                    Line.Reverse();
                }

                Flip = !Flip;
                Order.Add(Line);
            }

            return Order;
        }

        /// <summary>Drives the lines once and records what the blade moved.</summary>
        private static DragPass Drive
            (
            List<List<(Int32 Bx, Int32 By)>> Order,
            Double[,] LeftM,
            Grid Grid,
            Double BandM,
            HaulBuilderOptions Options,
            out Double LeftOutsideBandM
            )
        {
            Double[,] Now = (Double[,])LeftM.Clone();
            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            Double Bowl = Options.ScraperCapacityLcy / Math.Max(Options.SwellFactor, 1e-6);
            Double LiftM = Options.MaxDepthMm / Constants.MILLIMETERS_PER_METER;
            Double RadiusM = Options.MinimumTurningDiameterFt * Constants.HALF_SCALE * Constants.FEET_TO_METERS;
            Double Load = 0.0;
            List<((Int32 Bx, Int32 By) Cell, Double Bank)> Taken =
                new List<((Int32 Bx, Int32 By) Cell, Double Bank)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fills =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<IReadOnlyList<(Double X, Double Y)>> Lines = new List<IReadOnlyList<(Double X, Double Y)>>();
            Double WorkM = 0.0;
            Double TurnM = 0.0;
            (Double X, Double Y)? Last = null;
            foreach (List<(Int32 Bx, Int32 By)> Line in Order)
            {
                List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>(Line.Count);
                foreach ((Int32 Bx, Int32 By) Cell in Line)
                {
                    (Double X, Double Y) At = Grid.CellCenterXy(Cell.Bx, Cell.By);
                    if (Points.Count > 0)
                    {
                        WorkM += Gap(Points[Points.Count - 1], At);
                    }

                    Points.Add(At);
                    Double Miss = Now[Cell.By, Cell.Bx];
                    if (Miss > DEPTH_EPSILON_M)
                    {
                        Double Bank = Math.Min(Math.Min(Miss, LiftM) * CutPer, Bowl - Load);
                        if (Bank > 0.0)
                        {
                            Now[Cell.By, Cell.Bx] -= Bank / CutPer;
                            Load += Bank;
                            Taken.Add((Cell, Bank));
                        }
                    }
                    else if ((Miss < -DEPTH_EPSILON_M) && (Load > 0.0))
                    {
                        Double Bank = Math.Min(Math.Min(-Miss, SPREAD_LIFT_M) * FillPer, Load);
                        Now[Cell.By, Cell.Bx] += Bank / FillPer;
                        Load -= Bank;
                        Fills.Add((Cell, Bank / FillPer));
                    }
                }

                if (Last.HasValue)
                {
                    // A half circle, plus the shift when the next line is not one circle away.
                    Double Shift = Gap(Last.Value, Points[0]);
                    TurnM += (Math.PI * RadiusM) + Math.Abs(Shift - (2.0 * RadiusM));
                }

                Last = Points[Points.Count - 1];
                Lines.Add(Points);
            }

            // Soil with no low left ahead of it was not worth picking up. The last cuts are not taken.
            for (Int32 Index = Taken.Count - 1; (Index >= 0) && (Load > 0.0); Index -= 1)
            {
                Double Back = Math.Min(Taken[Index].Bank, Load);
                (Int32 Bx, Int32 By) Cell = Taken[Index].Cell;
                Now[Cell.By, Cell.Bx] += Back / CutPer;
                Load -= Back;
                Taken[Index] = (Cell, Taken[Index].Bank - Back);
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cuts =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Double Moved = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double Bank) Entry in Taken)
            {
                if (Entry.Bank > 0.0)
                {
                    Cuts.Add((Entry.Cell, Entry.Bank / CutPer));
                    Moved += Entry.Bank;
                }
            }

            LeftOutsideBandM = 0.0;
            foreach (Double Miss in Now)
            {
                if (!Double.IsNaN(Miss) && (Math.Abs(Miss) > BandM))
                {
                    LeftOutsideBandM += Math.Abs(Miss) - BandM;
                }
            }

            DragPass Result = new DragPass
            {
                Lines = Lines,
                DistanceM = WorkM + TurnM,
                Hours = ((WorkM / (Options.CutSpeedMph * Constants.MPH_TO_MPS))
                    + (TurnM / (Options.TurnSpeedMph * Constants.MPH_TO_MPS))) / Constants.SECONDS_PER_HOUR,
                MovedBcy = Moved,
            };
            if ((Cuts.Count > 0) && (Fills.Count > 0))
            {
                Result.Work = new Pass(
                    Cuts,
                    Fills,
                    Moved,
                    0.0,
                    Grid.CellCenterXy(Cuts[0].Cell.Bx, Cuts[0].Cell.By),
                    Grid.CellCenterXy(Cuts[Cuts.Count - 1].Cell.Bx, Cuts[Cuts.Count - 1].Cell.By),
                    Grid.CellCenterXy(Fills[0].Cell.Bx, Fills[0].Cell.By),
                    Grid.CellCenterXy(Fills[Fills.Count - 1].Cell.Bx, Fills[Fills.Count - 1].Cell.By))
                {
                    Finishing = true,
                    IsDragCoverage = true,
                    RibbonOrder = true,
                    Stage = HaulStage.Correcting,
                    SoilSource = RouteSoilSource.Leftover,
                };
            }

            return Result;
        }

        /// <summary>Straight distance between two points.</summary>
        private static Double Gap
            (
            (Double X, Double Y) From,
            (Double X, Double Y) To
            )
        {
            Double Dx = To.X - From.X;
            Double Dy = To.Y - From.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }
    }
}

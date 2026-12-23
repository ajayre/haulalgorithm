using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Decides when a finishing haul is no longer worth driving.
    /// It reads guided time, so a load that loops between small pieces is priced at what it costs.
    /// Every rule is off by default, and an off rule does not touch the plan.
    /// </summary>
    internal static class FinishStop
    {
        /// <summary>Fewest flow trips that can fix the cost median on a small field.</summary>
        internal const Int32 MIN_BASELINE_TRIPS = 10;

        /// <summary>Share of the expected full loads used to fix the cost median.</summary>
        private const Double BASELINE_SHARE = 0.5;

        /// <summary>
        /// Cost, as a multiple of the median, above which the stop rule may leave a haul when no late limit is set.
        /// </summary>
        private const Double STOP_RULE_RATIO = 1.5;

        /// <summary>Share of the bowl a haul must carry before its cost counts toward the median.</summary>
        private const Double MEDIAN_LOAD_SHARE = 0.5;

        /// <summary>Lifts a deep spot may take. Stops a spot that cannot be closed.</summary>
        private const Int32 MAX_DEEP_ROUNDS = 40;

        /// <summary>Square metres in one acre.</summary>
        internal const Double M2_PER_ACRE = 4046.8564224;

        /// <summary>Pan and road cells sit above this height, in metres.</summary>
        private const Double ROAD_CELL_M = 1e-5;

        /// <summary>Depth, in metres, below which two depths are the same.</summary>
        private const Double DEPTH_EPSILON_M = 1e-6;

        /// <summary>True when any rule can change the guided plan.</summary>
        /// <param name="Options">Tuning for this run.</param>
        /// <returns>True when the plan is checked after guidance.</returns>
        internal static Boolean IsOn
            (
            HaulOptimizationOptions Options
            )
        {
            return (Options.LateCostRatio > 0.0)
                || (Options.StopHaulingBcyPerAcre > 0.0)
                || (Options.DeepSpotMm > 0.0);
        }

        /// <summary>
        /// Flow trips that fix the cost median on this job.
        /// Half the full loads the cut would fill, held between 10 and the large-field count.
        /// </summary>
        /// <param name="CutBcy">Cut the field has to move, in bank cubic yards.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <returns>The number of leading flow trips.</returns>
        internal static Int32 CostBaselineTrips
            (
            Double CutBcy,
            Double BowlBcy
            )
        {
            if (!(BowlBcy > 0.0) || !(CutBcy > 0.0))
            {
                return StageCost.BASELINE_FLOW_TRIPS;
            }

            Double Share = Math.Round(BASELINE_SHARE * CutBcy / BowlBcy);
            return (Int32)Math.Clamp(Share, MIN_BASELINE_TRIPS, StageCost.BASELINE_FLOW_TRIPS);
        }

        /// <summary>True on a pan cell or a cell a road or pad owns.</summary>
        /// <param name="Roads">Road surface. Null when the field has none.</param>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <returns>True when the road tolerance applies.</returns>
        internal static Boolean IsRoadCell
            (
            RoadPadSurface? Roads,
            Int32 By,
            Int32 Bx
            )
        {
            return (Roads != null)
                && ((Roads.PanM[By, Bx] > ROAD_CELL_M) || (Roads.OwnerIndex[By, Bx] >= 0));
        }

        /// <summary>
        /// Signed miss after every planned pass, in metres. Positive is high.
        /// A cell the plan does not own is not a number.
        /// </summary>
        /// <param name="Grid">Survey, target, and the valid mask.</param>
        /// <param name="Passes">Published passes.</param>
        /// <param name="Roads">Road surface. Null when the field has none.</param>
        /// <param name="AddRoadStage">True when the road stage is not on <paramref name="Passes"/> yet.</param>
        /// <returns>The residual, indexed [row, col].</returns>
        internal static Double[,] ResidualM
            (
            Grid Grid,
            IReadOnlyList<Pass> Passes,
            RoadPadSurface? Roads,
            Boolean AddRoadStage
            )
        {
            Double[,] Left = new Double[Grid.Height, Grid.Width];
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx] || ((Roads != null) && Roads.Excluded[By, Bx]))
                    {
                        Left[By, Bx] = Double.NaN;
                        continue;
                    }

                    // The field target the finish check scores. Before the road is published, the grid still aims below it.
                    Double Design = Roads == null
                        ? Grid.Target[By, Bx]
                        : Roads.FieldDesignM[By, Bx] + Roads.PanM[By, Bx];
                    Left[By, Bx] = Grid.Existing[By, Bx] - Design;
                }
            }

            foreach (Pass Pass in Passes)
            {
                Shift(Left, Pass.CutCells, -1.0);
                Shift(Left, Pass.FillCells, 1.0);
            }

            if (Roads != null)
            {
                if (AddRoadStage && (Roads.StagePasses != null))
                {
                    foreach (Pass Pass in Roads.StagePasses)
                    {
                        Shift(Left, Pass.CutCells, -1.0);
                        Shift(Left, Pass.FillCells, 1.0);
                    }
                }

                Shift(Left, Roads.BladeCuts, -1.0);
                Shift(Left, Roads.BladeFills, 1.0);
            }

            return Left;
        }

        /// <summary>
        /// Cut left outside the band on the open field, in bank cubic yards per acre.
        /// </summary>
        /// <param name="LeftM">Residual in metres.</param>
        /// <param name="Grid">Cell area.</param>
        /// <param name="Roads">Road surface. Road cells are not field work.</param>
        /// <param name="BandM">Miss that still counts as done, in metres.</param>
        /// <returns>Bank cubic yards per acre.</returns>
        internal static Double CutLeftPerAcre
            (
            Double[,] LeftM,
            Grid Grid,
            RoadPadSurface? Roads,
            Double BandM
            )
        {
            Double SumM = 0.0;
            Int32 Cells = 0;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (Double.IsNaN(LeftM[By, Bx]) || IsRoadCell(Roads, By, Bx))
                    {
                        continue;
                    }

                    Cells += 1;
                    if (LeftM[By, Bx] > (BandM + DEPTH_EPSILON_M))
                    {
                        SumM += LeftM[By, Bx];
                    }
                }
            }

            return Cells == 0 ? 0.0 : SumM * Constants.M3_TO_CY * M2_PER_ACRE / Cells;
        }

        /// <summary>What the check left off the plan, and why it stopped.</summary>
        internal sealed class Choice
        {
            /// <summary>1-based hauls to leave, ascending.</summary>
            public List<Int32> Hauls = new List<Int32>();

            /// <summary>Median seconds per yard of the loads that count.</summary>
            public Double MedianSecondsPerBcy;

            /// <summary>Soil those hauls carried, in bank cubic yards.</summary>
            public Double LoadBcy;

            /// <summary>Guided seconds those hauls took.</summary>
            public Double Seconds;

            /// <summary>Cut left outside the band after they are gone, in bank cubic yards per acre.</summary>
            public Double LeftPerAcre;
        }

        /// <summary>
        /// Picks the hauls that cost too much for the soil they move, dearest first.
        /// A haul stays when leaving it would pass the per-acre limit, leave a deep spot, or touch a road.
        /// </summary>
        /// <param name="Passes">Guided hauls in drive order.</param>
        /// <param name="RouteSeconds">Guided seconds by 1-based haul.</param>
        /// <param name="LeftM">Residual after the whole plan. Updated for each haul left out.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Roads">Road surface. Null when the field has none.</param>
        /// <param name="Options">Limits and the grade band.</param>
        /// <returns>The hauls to leave.</returns>
        internal static Choice Choose
            (
            IReadOnlyList<Pass> Passes,
            IReadOnlyDictionary<Int32, Double> RouteSeconds,
            Double[,] LeftM,
            Grid Grid,
            RoadPadSurface? Roads,
            HaulBuilderOptions Options
            )
        {
            Choice Result = new Choice();
            HaulOptimizationOptions Rules = Options.Optimization;
            Double BandM = BandMetres(Options);
            Double LeftPerAcre = CutLeftPerAcre(LeftM, Grid, Roads, BandM);
            Result.LeftPerAcre = LeftPerAcre;
            if (!(Rules.LateCostRatio > 0.0) && !(Rules.StopHaulingBcyPerAcre > 0.0))
            {
                return Result;
            }

            Double Bowl = Options.ScraperCapacityLcy / Math.Max(Options.SwellFactor, 1e-6);
            List<Double> Costs = new List<Double>();
            List<(Double Cost, Int32 Number)> Ranked = new List<(Double Cost, Int32 Number)>();
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                if (Pass.Finishing || !(Pass.LoadBcy > 0.0)
                    || !RouteSeconds.TryGetValue(Index + 1, out Double Seconds))
                {
                    continue;
                }

                Double Cost = Seconds / Pass.LoadBcy;
                Ranked.Add((Cost, Index + 1));
                if (Pass.LoadBcy >= (MEDIAN_LOAD_SHARE * Bowl))
                {
                    Costs.Add(Cost);
                }
            }

            if (Costs.Count == 0)
            {
                // No load is half full. There is no fair price to compare with.
                return Result;
            }

            Double Median = StageCost.Median(Costs, Costs.Count);
            Result.MedianSecondsPerBcy = Median;
            Double Ratio = Rules.LateCostRatio > 0.0 ? Rules.LateCostRatio : STOP_RULE_RATIO;
            if (Rules.StopHaulingBcyPerAcre > 0.0)
            {
                // The per-acre rule bounds what is left, so cheaper scraps can be left under it too.
                Ratio = Math.Min(Ratio, STOP_RULE_RATIO);
            }

            Ranked.Sort((Left, Right) =>
            {
                Int32 Order = Right.Cost.CompareTo(Left.Cost);
                return Order != 0 ? Order : Left.Number.CompareTo(Right.Number);
            });
            Int32 FieldCells = FieldCellCount(LeftM, Roads);
            Double PerAcre = FieldCells == 0 ? 0.0 : Constants.M3_TO_CY * M2_PER_ACRE / FieldCells;
            Double DeepM = Rules.DeepSpotMm / Constants.MILLIMETERS_PER_METER;
            foreach ((Double Cost, Int32 Number) Item in Ranked)
            {
                if (Item.Cost <= (Ratio * Median))
                {
                    break;
                }

                Pass Pass = Passes[Item.Number - 1];
                Dictionary<(Int32 Bx, Int32 By), Double> Back = PutBack(Pass);
                Double Added = 0.0;
                Boolean Keep = false;
                foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Cell in Back)
                {
                    (Int32 Bx, Int32 By) At = Cell.Key;
                    if (IsRoadCell(Roads, At.By, At.Bx))
                    {
                        // A road is built to its own tolerance. Its soil is not a finishing scrap.
                        Keep = true;
                        break;
                    }

                    Double Before = LeftM[At.By, At.Bx];
                    if (Double.IsNaN(Before))
                    {
                        continue;
                    }

                    Double After = Before + Cell.Value;
                    if ((DeepM > 0.0) && (Math.Abs(After) > DeepM) && (Math.Abs(After) > Math.Abs(Before)))
                    {
                        Keep = true;
                        break;
                    }

                    Added += Beyond(After, BandM) - Beyond(Before, BandM);
                }

                Double Next = LeftPerAcre + (Added * PerAcre);
                if (Keep || ((Rules.StopHaulingBcyPerAcre > 0.0) && (Next > Rules.StopHaulingBcyPerAcre)))
                {
                    continue;
                }

                foreach (KeyValuePair<(Int32 Bx, Int32 By), Double> Cell in Back)
                {
                    LeftM[Cell.Key.By, Cell.Key.Bx] += Cell.Value;
                }

                LeftPerAcre = Next;
                Result.Hauls.Add(Item.Number);
                Result.LoadBcy += Pass.LoadBcy;
                Result.Seconds += RouteSeconds[Item.Number];
            }

            Result.Hauls.Sort();
            Result.LeftPerAcre = LeftPerAcre;
            return Result;
        }

        /// <summary>
        /// Builds trips for the spots deeper than the limit, one lift at a time.
        /// A low takes the nearest soil outside the band. A high goes to the nearest low.
        /// </summary>
        /// <param name="LeftM">Residual in metres. Updated for each trip.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Options">Limits, bowl, and reach.</param>
        /// <returns>Balanced trips. Empty when the limit is off or nothing is deep.</returns>
        internal static List<Pass> DeepTrips
            (
            Double[,] LeftM,
            Grid Grid,
            HaulBuilderOptions Options
            )
        {
            List<Pass> Trips = new List<Pass>();
            Double DeepM = Options.Optimization.DeepSpotMm / Constants.MILLIMETERS_PER_METER;
            if (!(DeepM > 0.0))
            {
                return Trips;
            }

            Double BandM = BandMetres(Options);
            Double LiftM = Options.MaxDepthMm / Constants.MILLIMETERS_PER_METER;
            Double Bowl = Options.ScraperCapacityLcy / Math.Max(Options.SwellFactor, 1e-6);
            Double ReachM = SmallLoadRules.ReachMetres(
                Options.Optimization.MultiPassReachFt,
                Options.MinimumTurningDiameterFt);
            // Past the reach, a trip has to pay for its own drive. A deep spot is hauled whatever it costs.
            Double AcrossFieldM = (Grid.Width + Grid.Height) * Grid.GridSizeM;
            for (Int32 Round = 0; Round < MAX_DEEP_ROUNDS; Round += 1)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> DeepCut = Collect(LeftM, DeepM, LiftM, High: true);
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> DeepFill = Collect(LeftM, DeepM, LiftM, High: false);
                if ((DeepCut.Count == 0) && (DeepFill.Count == 0))
                {
                    break;
                }

                List<Pass> Built = new List<Pass>();
                if (DeepFill.Count > 0)
                {
                    Built.AddRange(LeftoverPacker.PackCells(
                        Grid,
                        Collect(LeftM, BandM, LiftM, High: true),
                        DeepFill,
                        Bowl,
                        ReachM).Passes);
                    Apply(LeftM, Built);
                    DeepCut = Collect(LeftM, DeepM, LiftM, High: true);
                }

                if (DeepCut.Count > 0)
                {
                    List<Pass> More = LeftoverPacker.PackCells(
                        Grid,
                        DeepCut,
                        Collect(LeftM, BandM, LiftM, High: false),
                        Bowl,
                        ReachM).Passes;
                    Apply(LeftM, More);
                    Built.AddRange(More);
                }

                if (Built.Count == 0)
                {
                    if (ReachM >= AcrossFieldM)
                    {
                        break;
                    }

                    ReachM = AcrossFieldM;
                    continue;
                }

                foreach (Pass Trip in Built)
                {
                    Trip.Stage = HaulStage.Correcting;
                }

                Trips.AddRange(Built);
            }

            return Trips;
        }

        /// <summary>Counts the cells still past the deep limit.</summary>
        /// <param name="LeftM">Residual in metres.</param>
        /// <param name="DeepM">Limit in metres.</param>
        /// <returns>Cell count, and the worst cell with its signed miss.</returns>
        internal static (Int32 Cells, Double WorstM, Int32 Bx, Int32 By) DeepLeft
            (
            Double[,] LeftM,
            Double DeepM
            )
        {
            Int32 Cells = 0;
            Double Worst = 0.0;
            Int32 AtX = 0;
            Int32 AtY = 0;
            for (Int32 By = 0; By < LeftM.GetLength(0); By += 1)
            {
                for (Int32 Bx = 0; Bx < LeftM.GetLength(1); Bx += 1)
                {
                    if (Double.IsNaN(LeftM[By, Bx]) || (Math.Abs(LeftM[By, Bx]) <= (DeepM + DEPTH_EPSILON_M)))
                    {
                        continue;
                    }

                    Cells += 1;
                    if (Math.Abs(LeftM[By, Bx]) > Math.Abs(Worst))
                    {
                        Worst = LeftM[By, Bx];
                        AtX = Bx;
                        AtY = By;
                    }
                }
            }

            return (Cells, Worst, AtX, AtY);
        }

        /// <summary>Field cells outside the band, as the finishing list reports them.</summary>
        /// <param name="LeftM">Residual in metres.</param>
        /// <param name="Grid">Cell area and compaction.</param>
        /// <param name="BandM">Miss that counts as done, in metres.</param>
        /// <returns>One entry per cell.</returns>
        internal static List<FinishingCell> FinishingCells
            (
            Double[,] LeftM,
            Grid Grid,
            Double BandM
            )
        {
            List<FinishingCell> Output = new List<FinishingCell>();
            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    Double Miss = LeftM[By, Bx];
                    if (Double.IsNaN(Miss) || (Math.Abs(Miss) <= (BandM + DEPTH_EPSILON_M)))
                    {
                        continue;
                    }

                    Boolean High = Miss > 0.0;
                    Double Depth = Math.Abs(Miss);
                    Output.Add(new FinishingCell(
                        Bx,
                        By,
                        High ? HaulLaneBuilder.WorkKind.Cut : HaulLaneBuilder.WorkKind.Fill,
                        Depth,
                        Depth * CutPer * (High ? 1.0 : Grid.Compaction)));
                }
            }

            return Output;
        }

        /// <summary>The wider of the finish tolerance and the grade band, in metres.</summary>
        /// <param name="Options">Options for this run.</param>
        /// <returns>Band in metres.</returns>
        internal static Double BandMetres
            (
            HaulBuilderOptions Options
            )
        {
            return Math.Max(Options.ToleranceMm, Options.GradeToleranceMm) / Constants.MILLIMETERS_PER_METER;
        }

        /// <summary>Applies trips to the residual.</summary>
        /// <param name="LeftM">Residual in metres.</param>
        /// <param name="Passes">Trips to apply.</param>
        internal static void Apply
            (
            Double[,] LeftM,
            IReadOnlyList<Pass> Passes
            )
        {
            foreach (Pass Pass in Passes)
            {
                Shift(LeftM, Pass.CutCells, -1.0);
                Shift(LeftM, Pass.FillCells, 1.0);
            }
        }

        /// <summary>Soil past the band on a high cell. Zero on any other cell.</summary>
        private static Double Beyond
            (
            Double MissM,
            Double BandM
            )
        {
            return MissM > (BandM + DEPTH_EPSILON_M) ? MissM : 0.0;
        }

        /// <summary>Counts the open-field cells.</summary>
        private static Int32 FieldCellCount
            (
            Double[,] LeftM,
            RoadPadSurface? Roads
            )
        {
            Int32 Count = 0;
            for (Int32 By = 0; By < LeftM.GetLength(0); By += 1)
            {
                for (Int32 Bx = 0; Bx < LeftM.GetLength(1); Bx += 1)
                {
                    if (!Double.IsNaN(LeftM[By, Bx]) && !IsRoadCell(Roads, By, Bx))
                    {
                        Count += 1;
                    }
                }
            }

            return Count;
        }

        /// <summary>Change in each cell when a haul is not driven. Its cut comes back and its fill goes away.</summary>
        private static Dictionary<(Int32 Bx, Int32 By), Double> PutBack
            (
            Pass Pass
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Back = new Dictionary<(Int32 Bx, Int32 By), Double>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
            {
                Back.TryGetValue(Entry.Cell, out Double Have);
                Back[Entry.Cell] = Have + Entry.DepthM;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
            {
                Back.TryGetValue(Entry.Cell, out Double Have);
                Back[Entry.Cell] = Have - Entry.DepthM;
            }

            return Back;
        }

        /// <summary>Cells past a limit on one side, each at most one lift deep.</summary>
        private static List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Collect
            (
            Double[,] LeftM,
            Double LimitM,
            Double LiftM,
            Boolean High
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Output =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            for (Int32 By = 0; By < LeftM.GetLength(0); By += 1)
            {
                for (Int32 Bx = 0; Bx < LeftM.GetLength(1); Bx += 1)
                {
                    Double Miss = High ? LeftM[By, Bx] : -LeftM[By, Bx];
                    if (!Double.IsNaN(Miss) && (Miss > (LimitM + DEPTH_EPSILON_M)))
                    {
                        Output.Add(((Bx, By), Math.Min(Miss, LiftM)));
                    }
                }
            }

            return Output;
        }

        /// <summary>Moves cells by a signed depth.</summary>
        private static void Shift
            (
            Double[,] LeftM,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells,
            Double Sign
            )
        {
            if (Cells == null)
            {
                return;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if ((Entry.Cell.Bx < 0) || (Entry.Cell.By < 0)
                    || (Entry.Cell.By >= LeftM.GetLength(0)) || (Entry.Cell.Bx >= LeftM.GetLength(1)))
                {
                    continue;
                }

                LeftM[Entry.Cell.By, Entry.Cell.Bx] += Sign * Entry.DepthM;
            }
        }
    }
}

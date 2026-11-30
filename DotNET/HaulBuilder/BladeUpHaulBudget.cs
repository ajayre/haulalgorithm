using System;
using System.Collections.Generic;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Keeps several cut pieces on one haul, and splits only when the blade-up
    /// travel between those pieces would pass the cap. A gap the guidance draws
    /// as a connector is blade-up. A hop the guidance still cuts through is not.
    /// </summary>
    internal static class BladeUpHaulBudget
    {
        /// <summary>
        /// Depth below which a leftover sliver is empty, in metres.
        /// </summary>
        private const Double DEPTH_EPSILON_M = 1e-6;

        /// <summary>
        /// Volume difference, in bank cubic yards, that still counts as the same soil.
        /// </summary>
        private const Double VOLUME_EPSILON_BCY = 1e-4;

        /// <summary>
        /// The blade-up distances after a pass through the route.
        /// </summary>
        internal sealed class Report
        {
            /// <summary>
            /// Initializes the report.
            /// </summary>
            /// <param name="CapM">The cap, in metres. Zero means the cap is off.</param>
            /// <param name="Changed">True when at least one haul was split.</param>
            /// <param name="BladeUpM">Blade-up that a haul still drives, in metres.</param>
            /// <param name="MaxOnOneHaulM">The most blade-up one haul still drives.</param>
            /// <param name="HaulsSplit">Hauls that were divided because the next gap did not fit.</param>
            /// <param name="HaulsLeftOverCap">Hauls left whole because their cells could not be regrouped safely.</param>
            internal Report
                (
                Double CapM,
                Boolean Changed,
                Double BladeUpM,
                Double MaxOnOneHaulM,
                Int32 HaulsSplit,
                Int32 HaulsLeftOverCap
                )
            {
                this.CapM = CapM;
                this.Changed = Changed;
                this.BladeUpM = BladeUpM;
                this.MaxOnOneHaulM = MaxOnOneHaulM;
                this.HaulsSplit = HaulsSplit;
                this.HaulsLeftOverCap = HaulsLeftOverCap;
            }

            /// <summary>Gets the cap in metres. Zero means the cap is off.</summary>
            internal Double CapM { get; }

            /// <summary>Gets whether the route list changed.</summary>
            internal Boolean Changed { get; }

            /// <summary>Gets the blade-up that remains inside hauls, in metres.</summary>
            internal Double BladeUpM { get; }

            /// <summary>Gets the most blade-up one haul still drives, in metres.</summary>
            internal Double MaxOnOneHaulM { get; }

            /// <summary>Gets how many hauls were divided at the cap.</summary>
            internal Int32 HaulsSplit { get; }

            /// <summary>Gets how many hauls stayed over the cap.</summary>
            internal Int32 HaulsLeftOverCap { get; }

            /// <summary>
            /// One line for the plan log.
            /// </summary>
            /// <returns>The cap, the driven blade-up, and how many hauls were split.</returns>
            internal String Line()
            {
                return String.Format(
                    CultureInfo.InvariantCulture,
                    "Blade-up cap {0:F0} m. Driven blade-up {1:F1} m. Max on one haul {2:F1} m. Hauls split by the cap {3}. Hauls left over the cap {4}.",
                    CapM,
                    BladeUpM,
                    MaxOnOneHaulM,
                    HaulsSplit,
                    HaulsLeftOverCap);
            }
        }

        /// <summary>
        /// Applies the cap to every haul. Pieces whose connectors fit stay on one haul.
        /// </summary>
        /// <param name="Route">Route rewritten in place.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CapM">Most blade-up one haul may drive, in metres. Zero or less does not split.</param>
        /// <param name="BladeWidthM">Blade width in metres.</param>
        /// <param name="TurningCircleFt">Turning-circle diameter in feet.</param>
        /// <returns>The distances and whether the route changed.</returns>
        internal static Report Apply
            (
            Route Route,
            Grid Grid,
            Double CapM,
            Double BladeWidthM,
            Double TurningCircleFt
            )
        {
            Report Empty = new Report(CapM, false, 0.0, 0.0, 0, 0);
            if ((Route == null) || (Route.OrderedPasses == null) || (Grid == null))
            {
                return Empty;
            }

            List<Pass> Rewritten = new List<Pass>();
            Boolean Changed = false;
            Double BladeUpM = 0.0;
            Double MaxOnOneHaulM = 0.0;
            Int32 HaulsSplit = 0;
            Int32 LeftOver = 0;
            foreach (Pass Pass in Route.OrderedPasses)
            {
                List<Pass> Parts = Split(
                    Pass,
                    Grid,
                    CapM,
                    BladeWidthM,
                    TurningCircleFt,
                    out Double ThisBladeUpM,
                    out Double ThisMaxM,
                    out Boolean ThisSplit,
                    out Boolean ThisLeft);
                if (Parts.Count != 1)
                {
                    Changed = true;
                }

                if (ThisSplit)
                {
                    HaulsSplit += 1;
                }

                if (ThisLeft)
                {
                    LeftOver += 1;
                }

                BladeUpM += ThisBladeUpM;
                if (ThisMaxM > MaxOnOneHaulM)
                {
                    MaxOnOneHaulM = ThisMaxM;
                }

                Rewritten.AddRange(Parts);
            }

            if (Changed)
            {
                // The pieces keep the order they already had inside the haul.
                Route.OrderedPasses.Clear();
                Route.OrderedPasses.AddRange(Rewritten);
                Route.Order = new List<Int32>();
                for (Int32 Index = 0; Index < Rewritten.Count; Index += 1)
                {
                    Route.Order.Add(Index);
                }
            }

            return new Report(CapM, Changed, BladeUpM, MaxOnOneHaulM, HaulsSplit, LeftOver);
        }

        /// <summary>
        /// Splits one haul where the next connector would pass the cap.
        /// A single group is the same haul object.
        /// </summary>
        /// <param name="Pass">The haul.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CapM">Blade-up cap in metres.</param>
        /// <param name="BladeWidthM">Blade width in metres.</param>
        /// <param name="TurningCircleFt">Turning-circle diameter in feet.</param>
        /// <param name="BladeUpM">Blade-up this haul's groups still drive.</param>
        /// <param name="MaxOnOneHaulM">The most blade-up one of those groups drives.</param>
        /// <param name="Split">True when the cap divided this haul.</param>
        /// <param name="LeftOverCap">True when the haul stayed over the cap.</param>
        /// <returns>The haul, or the groups the cap produced.</returns>
        private static List<Pass> Split
            (
            Pass Pass,
            Grid Grid,
            Double CapM,
            Double BladeWidthM,
            Double TurningCircleFt,
            out Double BladeUpM,
            out Double MaxOnOneHaulM,
            out Boolean Split,
            out Boolean LeftOverCap
            )
        {
            List<Pass> Same = new List<Pass> { Pass };
            BladeUpM = 0.0;
            MaxOnOneHaulM = 0.0;
            Split = false;
            LeftOverCap = false;
            if ((Pass == null) || Pass.Finishing || (Pass.CutCells == null) || (Pass.CutCells.Count == 0))
            {
                return Same;
            }

            if (BladeWidthM <= 0.0)
            {
                return Same;
            }

            // The same planner the picture uses, so a gap counts only when the blade lifts.
            CoveragePlanner.PlanResult Planned = Pass.RibbonOrder
                ? CoveragePlanner.PlanRibbon(Pass.CutCells, Grid, BladeWidthM, TurningCircleFt)
                : CoveragePlanner.Plan(Pass.CutCells, Grid, BladeWidthM);
            if ((Planned.Runs == null) || (Planned.Runs.Count == 0))
            {
                return Same;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double PassVolume = Volume(Pass.CutCells, CutPer);

            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Groups =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Current =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Double UsedM = 0.0;
            Boolean HasEnd = false;
            (Double X, Double Y) PreviousEnd = (0.0, 0.0);
            foreach (CoveragePlanner.Run Run in Planned.Runs)
            {
                if ((Run.Cells == null) || (Run.Cells.Count == 0))
                {
                    continue;
                }

                if (HasEnd && (Current.Count > 0))
                {
                    Double GapM = Distance(PreviousEnd, Run.StartXy);
                    // The next piece does not fit. It starts its own haul, so this gap is not driven.
                    if ((CapM > 0.0) && ((UsedM + GapM) > CapM))
                    {
                        if (UsedM > MaxOnOneHaulM)
                        {
                            MaxOnOneHaulM = UsedM;
                        }

                        Groups.Add(Current);
                        Current = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                        UsedM = 0.0;
                        Split = true;
                    }
                    else
                    {
                        UsedM += GapM;
                        BladeUpM += GapM;
                    }
                }

                Current.AddRange(Run.Cells);
                PreviousEnd = Run.EndXy;
                HasEnd = true;
            }

            if (UsedM > MaxOnOneHaulM)
            {
                MaxOnOneHaulM = UsedM;
            }

            if (Current.Count > 0)
            {
                Groups.Add(Current);
            }

            // A cell the coverage plan left off a run still belongs to this haul.
            // It stays with the last group so the split does not drop the soil.
            HashSet<(Int32 Bx, Int32 By)> Placed = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Group in Groups)
            {
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Group)
                {
                    Placed.Add(Entry.Cell);
                }
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Missed =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
            {
                if (!Placed.Contains(Entry.Cell))
                {
                    Missed.Add(Entry);
                }
            }

            if (Missed.Count > 0)
            {
                if (Groups.Count == 0)
                {
                    Groups.Add(Missed);
                }
                else
                {
                    Groups[Groups.Count - 1].AddRange(Missed);
                }
            }

            if (Groups.Count <= 1)
            {
                BladeUpM = UsedM;
                MaxOnOneHaulM = UsedM;
                LeftOverCap = (CapM > 0.0) && (UsedM > CapM);
                return Same;
            }

            Double FillScale = Grid.Compaction > 0.0 ? Grid.Compaction : 1.0;
            Double FillPer = CutPer * FillScale;
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Fills =
                ShareFill(Pass.FillCells, Groups, CutPer, FillPer);
            List<Pass> Built = new List<Pass>();
            for (Int32 Index = 0; Index < Groups.Count; Index += 1)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut = Groups[Index];
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = Fills[Index];
                if (Cut.Count == 0)
                {
                    continue;
                }

                Built.Add(Fill.Count == 0
                    ? RebuildCutOnly(Pass, Cut, Grid, CutPer)
                    : Rebuild(Pass, Cut, Fill, Grid, CutPer));
            }

            if (Built.Count == 0)
            {
                return Same;
            }

            // A split that does not carry the same soil is rejected. The haul stays whole.
            Double BuiltVolume = 0.0;
            foreach (Pass Part in Built)
            {
                BuiltVolume += Part.LoadBcy;
            }

            if (Math.Abs(BuiltVolume - PassVolume) > VOLUME_EPSILON_BCY)
            {
                BladeUpM = Planned.ConnectorDistanceM;
                MaxOnOneHaulM = BladeUpM;
                LeftOverCap = (CapM > 0.0) && (BladeUpM > CapM);
                Split = false;
                return Same;
            }

            return Built;
        }

        /// <summary>
        /// Builds a haul for one group and keeps the parent haul's labels.
        /// </summary>
        /// <param name="Source">Haul the group was taken from.</param>
        /// <param name="Cut">Cut cells of the group, in drive order.</param>
        /// <param name="Fill">Fill cells assigned to the group.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut depth.</param>
        /// <returns>The group as its own haul.</returns>
        private static Pass Rebuild
            (
            Pass Source,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Grid Grid,
            Double CutPer
            )
        {
            Double LoadBcy = Volume(Cut, CutPer);
            // The cells are already in drive order. BuildPass must not hop them.
            Pass Built = Passes.BuildPass(
                Grid,
                Cut,
                Fill,
                LoadBcy,
                Obstacles.EMPTY_OBSTACLES,
                Ordered: true);
            CopyLabels(Source, Built);
            return Built;
        }

        /// <summary>
        /// Builds a haul that has cut and no spread yet. The balance step places the spread.
        /// </summary>
        /// <param name="Source">Haul the group was taken from.</param>
        /// <param name="Cut">Cut cells of the group.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut depth.</param>
        /// <returns>The group as its own haul.</returns>
        private static Pass RebuildCutOnly
            (
            Pass Source,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            Grid Grid,
            Double CutPer
            )
        {
            Double LoadBcy = Volume(Cut, CutPer);
            (Double X, Double Y) Start = Grid.CellCenterXy(Cut[0].Cell.Bx, Cut[0].Cell.By);
            (Double X, Double Y) End = Grid.CellCenterXy(Cut[Cut.Count - 1].Cell.Bx, Cut[Cut.Count - 1].Cell.By);
            Pass Built = new Pass(
                Cut,
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(),
                LoadBcy,
                0.0,
                Start,
                End,
                End,
                End);
            CopyLabels(Source, Built);
            return Built;
        }

        /// <summary>
        /// Copies the labels a later stage uses to recognise the haul.
        /// </summary>
        /// <param name="Source">The parent haul.</param>
        /// <param name="Built">The group haul.</param>
        private static void CopyLabels
            (
            Pass Source,
            Pass Built
            )
        {
            Built.Stage = Source.Stage;
            Built.RibbonOrder = Source.RibbonOrder;
            Built.StackedLifts = Source.StackedLifts;
            Built.Finishing = false;
            Built.SoilSource = Source.SoilSource;
            Built.LastTouchedRoute = Source.LastTouchedRoute;
            Built.CutHeadingDeg = Source.CutHeadingDeg;
            Built.FillHeadingDeg = Source.FillHeadingDeg;
        }

        /// <summary>
        /// Gives each group a share of the fill whose placed volume matches that group's cut.
        /// </summary>
        /// <param name="Fill">Fill cells of the original haul.</param>
        /// <param name="Groups">Cut groups, in drive order.</param>
        /// <param name="CutPer">Bank cubic yards per metre of cut depth.</param>
        /// <param name="FillPer">Bank cubic yards per metre of fill depth, including shrink.</param>
        /// <returns>One fill list per group.</returns>
        private static List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> ShareFill
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Groups,
            Double CutPer,
            Double FillPer
            )
        {
            List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>> Shares =
                new List<List<((Int32 Bx, Int32 By) Cell, Double DepthM)>>();
            Double[] Target = new Double[Groups.Count];
            Double[] Have = new Double[Groups.Count];
            for (Int32 Index = 0; Index < Groups.Count; Index += 1)
            {
                Shares.Add(new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>());
                Target[Index] = Volume(Groups[Index], CutPer);
            }

            Int32 Group = 0;
            if (Fill != null)
            {
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Fill)
                {
                    Double Left = Entry.DepthM;
                    while ((Left > DEPTH_EPSILON_M) && (Group < Groups.Count))
                    {
                        Double NeedBcy = Target[Group] - Have[Group];
                        if (NeedBcy <= VOLUME_EPSILON_BCY)
                        {
                            Group += 1;
                            continue;
                        }

                        Double NeedDepth = NeedBcy / FillPer;
                        Double Take = Left < NeedDepth ? Left : NeedDepth;
                        Shares[Group].Add((Entry.Cell, Take));
                        Have[Group] += Take * FillPer;
                        Left -= Take;
                    }

                    // The last group keeps any depth the targets did not claim.
                    if ((Left > DEPTH_EPSILON_M) && (Shares.Count > 0))
                    {
                        Shares[Shares.Count - 1].Add((Entry.Cell, Left));
                    }
                }
            }

            return Shares;
        }

        /// <summary>
        /// Bank volume of a cell list.
        /// </summary>
        /// <param name="Cells">Cells and depths.</param>
        /// <param name="PerDepth">Bank cubic yards per metre of depth.</param>
        /// <returns>The volume. Zero when the list is empty.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double PerDepth
            )
        {
            Double Sum = 0.0;
            if (Cells == null)
            {
                return Sum;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Sum += Entry.DepthM * PerDepth;
            }

            return Sum;
        }

        /// <summary>
        /// Straight distance between two points, in metres.
        /// </summary>
        /// <param name="From">Start.</param>
        /// <param name="To">End.</param>
        /// <returns>The distance.</returns>
        private static Double Distance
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

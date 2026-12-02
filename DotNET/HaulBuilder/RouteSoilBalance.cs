using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Keeps every route's bowl empty: the soil it cuts is the soil it spreads,
    /// and nothing is left in the bowl for the next route.
    /// </summary>
    static public class RouteSoilBalance
    {
        /// <summary>
        /// Cut and spread may differ by this many bank cubic yards and still count as equal.
        /// </summary>
        public const Double TOLERANCE_BCY = 0.01;

        /// <summary>A route whose cut is below this share of the bowl is flagged.</summary>
        public const Double TINY_LOAD_FRACTION = 0.01;

        /// <summary>
        /// Depth below which a cell no longer holds soil, in metres.
        /// </summary>
        private const Double DEPTH_EPSILON_M = 1e-6;

        /// <summary>
        /// How many cells beyond a route's own fill the remainder may step.
        /// Farther than this is another route's ground.
        /// </summary>
        private const Int32 ROUTE_NEIGHBOR_CELLS = 1;

        /// <summary>
        /// When true, <see cref="HaulBuilderEngine"/> throws after publishing a route
        /// whose cut and spread still differ. Tests set this. Designer leaves it false and warns.
        /// </summary>
        public static Boolean ThrowOnImbalance { get; set; }

        /// <summary>
        /// Moves a one-sided remainder onto the nearest receiving route.
        /// The receiver then owns both the cut and the fill. An empty receiver list does nothing.
        /// </summary>
        /// <param name="Receivers">Routes that can take the soil. Null or empty leaves the remainder where it is.</param>
        /// <param name="Remainder">Routes that have only cut or only fill.</param>
        /// <param name="Grid">Field grid for the distance.</param>
        public static void GiveRemainder
            (
            IList<Pass> Receivers,
            IReadOnlyList<Pass> Remainder,
            Grid Grid
            )
        {
            if (Receivers == null)
            {
                throw new ArgumentNullException(nameof(Receivers));
            }

            if (Remainder == null)
            {
                throw new ArgumentNullException(nameof(Remainder));
            }

            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            if ((Receivers.Count == 0) || (Remainder.Count == 0))
            {
                return;
            }

            foreach (Pass Orphan in Remainder)
            {
                // The scrap travels with the route that already holds the other side.
                Pass Receiver = NearestReceiver(Receivers, Orphan, Grid);
                if (Orphan.CutCells.Count > 0)
                {
                    Int32 Before = Receiver.CutCells.Count;
                    Receiver.CutCells.AddRange(Orphan.CutCells);
                    // The scrap is another piece. The host's pieces stay in front.
                    if ((Receiver.CutPieceEnds != null)
                        && (Receiver.CutPieceEnds.Count > 0)
                        && (Receiver.CutPieceEnds[Receiver.CutPieceEnds.Count - 1] == Before))
                    {
                        if ((Orphan.CutPieceEnds != null)
                            && (Orphan.CutPieceEnds.Count > 0)
                            && (Orphan.CutPieceEnds[Orphan.CutPieceEnds.Count - 1] == Orphan.CutCells.Count))
                        {
                            foreach (Int32 End in Orphan.CutPieceEnds)
                            {
                                Receiver.CutPieceEnds.Add(Before + End);
                            }
                        }
                        else
                        {
                            Receiver.CutPieceEnds.Add(Receiver.CutCells.Count);
                        }

                        Receiver.CutPieceStamp = Receiver.CutPieceEnds.Count;
                    }
                }

                if (Orphan.FillCells.Count > 0)
                {
                    Receiver.FillCells.AddRange(Orphan.FillCells);
                }

                if (Orphan.LastTouchedRoute > 0)
                {
                    Receiver.LastTouchedRoute = Orphan.LastTouchedRoute;
                }
            }
        }

        /// <summary>
        /// Spreads or shaves each route until its spread matches its cut, or no low remains on that route.
        /// A fill-only route is removed. A cut-only route is given fill on the nearest low inside it.
        /// </summary>
        /// <param name="Passes">Routes in drive order. Updated in place.</param>
        /// <param name="Grid">Field grid. Design fill is target minus existing.</param>
        /// <param name="ReservedFill">
        /// Fill already given to another route. Those cells are not a low for this list.
        /// </param>
        public static void CloseBowls
            (
            IList<Pass> Passes,
            Grid Grid,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>? ReservedFill = null
            )
        {
            if (Passes == null)
            {
                throw new ArgumentNullException(nameof(Passes));
            }

            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            Double MaxDepthM = Grid.MaxDepthMm > 0.0
                ? Grid.MaxDepthMm / Constants.MILLIMETERS_PER_METER
                : Double.PositiveInfinity;
            Dictionary<(Int32 Bx, Int32 By), Double> Reserved = DepthByCell(ReservedFill);

            // A fill-only route would spread soil the bowl does not hold.
            for (Int32 Index = Passes.Count - 1; Index >= 0; Index -= 1)
            {
                Pass Pass = Passes[Index];
                // The land plane is not a scraper bowl. Leave its cells on the pass.
                if (Pass.Finishing)
                {
                    continue;
                }

                Double CutBcy = Volume(Pass.CutCells, CutPer);
                Double SpreadBcy = Volume(Pass.FillCells, FillPer);
                if ((CutBcy <= DEPTH_EPSILON_M) && (SpreadBcy <= DEPTH_EPSILON_M))
                {
                    Passes.RemoveAt(Index);
                    continue;
                }

                if (CutBcy <= DEPTH_EPSILON_M)
                {
                    Passes.RemoveAt(Index);
                }
            }

            Dictionary<(Int32 Bx, Int32 By), Double> Assigned = new Dictionary<(Int32 Bx, Int32 By), Double>();
            HashSet<(Int32 Bx, Int32 By)> CutCells = new HashSet<(Int32 Bx, Int32 By)>();
            foreach (Pass Pass in Passes)
            {
                AddDepth(Assigned, Pass.FillCells);
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.CutCells)
                {
                    if (Entry.DepthM > DEPTH_EPSILON_M)
                    {
                        CutCells.Add(Entry.Cell);
                    }
                }
            }

            for (Int32 Index = Passes.Count - 1; Index >= 0; Index -= 1)
            {
                Pass Pass = Passes[Index];
                if (Pass.Finishing)
                {
                    continue;
                }

                BalancePass(Pass, Grid, CutPer, FillPer, MaxDepthM, Assigned, Reserved, CutCells);
                Double CutBcy = Volume(Pass.CutCells, CutPer);
                Double SpreadBcy = Volume(Pass.FillCells, FillPer);
                if ((CutBcy <= DEPTH_EPSILON_M) && (SpreadBcy <= DEPTH_EPSILON_M))
                {
                    // The shave already dropped most of the depth. Drop whatever dust remains.
                    SubtractDepth(Assigned, Pass.FillCells);
                    Passes.RemoveAt(Index);
                    continue;
                }

                // Shaving can remove the last of a fill that had no matching cut.
                if (CutBcy <= DEPTH_EPSILON_M)
                {
                    SubtractDepth(Assigned, Pass.FillCells);
                    Passes.RemoveAt(Index);
                }
            }
        }

        /// <summary>
        /// Lists every route whose cut and spread differ by more than <see cref="TOLERANCE_BCY"/>.
        /// </summary>
        /// <param name="Passes">Routes in drive order.</param>
        /// <param name="Grid">Field grid for the bank-volume conversion.</param>
        /// <returns>One issue per unbalanced route. Empty when every bowl ends empty.</returns>
        public static List<RouteSoilIssue> Check
            (
            IReadOnlyList<Pass> Passes,
            Grid Grid
            )
        {
            if (Passes == null)
            {
                throw new ArgumentNullException(nameof(Passes));
            }

            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * Grid.Compaction;
            List<RouteSoilIssue> Issues = new List<RouteSoilIssue>();
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                // A finishing pass is the land plane. It is not a scraper load to balance.
                if (Pass.Finishing)
                {
                    continue;
                }

                Double CutBcy = Volume(Pass.CutCells, CutPer);
                Double SpreadBcy = Volume(Pass.FillCells, FillPer);
                if (Math.Abs(CutBcy - SpreadBcy) <= TOLERANCE_BCY)
                {
                    continue;
                }

                Int32 RouteNumber = Index + 1;
                // A route that never received soil from somewhere else last touched it itself.
                Int32 LastTouched = Pass.LastTouchedRoute > 0
                    ? Pass.LastTouchedRoute
                    : RouteNumber;
                Issues.Add(new RouteSoilIssue(
                    RouteNumber,
                    Pass.Stage,
                    ResolveSource(Pass),
                    LastTouched,
                    CutBcy,
                    SpreadBcy));
            }

            return Issues;
        }

        /// <summary>
        /// Lists routes whose cut is under one percent of the bowl. A balanced tiny
        /// load is still listed. It is not a soil-balance failure.
        /// </summary>
        /// <param name="Passes">Routes in drive order.</param>
        /// <param name="Grid">Field grid for the bank-volume conversion.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <returns>One issue per tiny route. Empty when the bowl is not positive.</returns>
        public static List<RouteSoilIssue> FindTinyLoads
            (
            IReadOnlyList<Pass> Passes,
            Grid Grid,
            Double BowlBcy
            )
        {
            if (Passes == null)
            {
                throw new ArgumentNullException(nameof(Passes));
            }

            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            List<RouteSoilIssue> Issues = new List<RouteSoilIssue>();
            if (!(BowlBcy > 0.0))
            {
                return Issues;
            }

            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double Limit = TINY_LOAD_FRACTION * BowlBcy;
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                // The finishing pass is the land plane, not a scraper speck.
                if (Pass.Finishing)
                {
                    continue;
                }

                Double CutBcy = Volume(Pass.CutCells, CutPer);
                if (CutBcy >= Limit)
                {
                    continue;
                }

                Int32 RouteNumber = Index + 1;
                Int32 LastTouched = Pass.LastTouchedRoute > 0
                    ? Pass.LastTouchedRoute
                    : RouteNumber;
                Double SpreadBcy = Volume(Pass.FillCells, CutPer * Grid.Compaction);
                Issues.Add(new RouteSoilIssue(
                    RouteNumber,
                    Pass.Stage,
                    ResolveSource(Pass),
                    LastTouched,
                    CutBcy,
                    SpreadBcy,
                    TinyLoad: true,
                    BowlBcy: BowlBcy));
            }

            return Issues;
        }

        /// <summary>
        /// Short name of a haul stage, for the Designer warning.
        /// </summary>
        /// <param name="Stage">Stage stored on the route.</param>
        /// <returns>The label.</returns>
        public static String StageLabel
            (
            HaulStage Stage
            )
        {
            switch (Stage)
            {
                case HaulStage.Clusters:
                    return "clusters";
                case HaulStage.ThinCut:
                    return "thin-cut";
                case HaulStage.Correcting:
                    return "correcting";
                case HaulStage.Road:
                    return "road";
                default:
                    return "flow";
            }
        }

        /// <summary>
        /// Short name of a soil source, for the Designer warning.
        /// </summary>
        /// <param name="Source">Source stored on the route, or the stage when it was never set.</param>
        /// <returns>The label.</returns>
        public static String SourceLabel
            (
            RouteSoilSource Source
            )
        {
            switch (Source)
            {
                case RouteSoilSource.ThinCut:
                    return "thin-cut";
                case RouteSoilSource.Cluster:
                    return "cluster";
                case RouteSoilSource.Cleanup:
                    return "cleanup";
                case RouteSoilSource.Packing:
                    return "packing";
                case RouteSoilSource.Leftover:
                    return "leftover";
                case RouteSoilSource.Road:
                    return "road";
                case RouteSoilSource.Correcting:
                    return "correcting";
                case RouteSoilSource.Sweep:
                    return "sweep";
                default:
                    return "flow";
            }
        }

        /// <summary>
        /// Uses the explicit source, or the haul stage when packing never retagged the route.
        /// </summary>
        /// <param name="Pass">Route to label.</param>
        /// <returns>The source the warning should name.</returns>
        private static RouteSoilSource ResolveSource
            (
            Pass Pass
            )
        {
            if (Pass.SoilSource != RouteSoilSource.Unspecified)
            {
                return Pass.SoilSource;
            }

            switch (Pass.Stage)
            {
                case HaulStage.ThinCut:
                    return RouteSoilSource.ThinCut;
                case HaulStage.Clusters:
                    return RouteSoilSource.Cluster;
                case HaulStage.Road:
                    return RouteSoilSource.Road;
                case HaulStage.Correcting:
                    return RouteSoilSource.Correcting;
                default:
                    return RouteSoilSource.Flow;
            }
        }

        /// <summary>
        /// Brings one route's spread to its cut. Stops when the difference is inside tolerance
        /// or the route has no remaining low.
        /// </summary>
        /// <param name="Pass">Route to balance.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutPer">Bank cubic yards of one metre of cut.</param>
        /// <param name="FillPer">Bank cubic yards of one metre of fill.</param>
        /// <param name="MaxDepthM">Deepest one entry on a cell may be, in metres.</param>
        /// <param name="Assigned">Fill depth already placed, by cell. Updated.</param>
        /// <param name="Reserved">Fill depth owned by another route.</param>
        /// <param name="CutCells">Cells this job cuts. Spread does not land on them.</param>
        private static void BalancePass
            (
            Pass Pass,
            Grid Grid,
            Double CutPer,
            Double FillPer,
            Double MaxDepthM,
            Dictionary<(Int32 Bx, Int32 By), Double> Assigned,
            Dictionary<(Int32 Bx, Int32 By), Double> Reserved,
            HashSet<(Int32 Bx, Int32 By)> CutCells
            )
        {
            // A handful of cells closes the bowl. The guard stops a cell that can take nothing.
            for (Int32 Guard = 0; Guard < 64; Guard += 1)
            {
                Double CutBcy = Volume(Pass.CutCells, CutPer);
                Double SpreadBcy = Volume(Pass.FillCells, FillPer);
                Double Difference = CutBcy - SpreadBcy;
                if (Math.Abs(Difference) <= TOLERANCE_BCY)
                {
                    return;
                }

                if (Difference > 0.0)
                {
                    // The planned fill cannot hold the load. Dump the rest on this route's nearest low.
                    if (!TryAddSpread(
                        Pass,
                        Grid,
                        Difference,
                        FillPer,
                        MaxDepthM,
                        Assigned,
                        Reserved,
                        CutCells))
                    {
                        return;
                    }
                }
                else
                {
                    // Spreading more than the bowl holds would carry soil into the next route.
                    if (!ShaveSpread(Pass, Grid, -Difference, FillPer, Assigned))
                    {
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Adds fill on the nearest low that still belongs to the route.
        /// </summary>
        /// <param name="Pass">Route that still holds soil.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="NeedBcy">Spread still required, in BCY.</param>
        /// <param name="FillPer">Bank cubic yards of one metre of fill.</param>
        /// <param name="MaxDepthM">Deepest one entry on a cell may be, in metres.</param>
        /// <param name="Assigned">Fill depth already placed. Updated when a cell takes soil.</param>
        /// <param name="Reserved">Fill depth owned by another route.</param>
        /// <param name="CutCells">Cells this job cuts.</param>
        /// <returns>True when some soil was placed.</returns>
        private static Boolean TryAddSpread
            (
            Pass Pass,
            Grid Grid,
            Double NeedBcy,
            Double FillPer,
            Double MaxDepthM,
            Dictionary<(Int32 Bx, Int32 By), Double> Assigned,
            Dictionary<(Int32 Bx, Int32 By), Double> Reserved,
            HashSet<(Int32 Bx, Int32 By)> CutCells
            )
        {
            (Int32 Bx, Int32 By)? Best = null;
            Double BestDistance = Double.MaxValue;
            Double BestTakeM = 0.0;
            (Double X, Double Y) From = SpreadFrom(Pass, Grid);
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
            {
                Consider(
                    Entry.Cell,
                    false,
                    Pass,
                    Grid,
                    NeedBcy,
                    FillPer,
                    MaxDepthM,
                    Assigned,
                    Reserved,
                    CutCells,
                    From,
                    ref Best,
                    ref BestDistance,
                    ref BestTakeM);
            }

            // The planned fill is full. One cell past it is still this route's patch.
            if (!Best.HasValue)
            {
                IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Anchors =
                    Pass.FillCells.Count > 0 ? Pass.FillCells : Pass.CutCells;
                foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Anchor in Anchors)
                {
                    for (Int32 Dy = -ROUTE_NEIGHBOR_CELLS; Dy <= ROUTE_NEIGHBOR_CELLS; Dy += 1)
                    {
                        for (Int32 Dx = -ROUTE_NEIGHBOR_CELLS; Dx <= ROUTE_NEIGHBOR_CELLS; Dx += 1)
                        {
                            Consider(
                                (Anchor.Cell.Bx + Dx, Anchor.Cell.By + Dy),
                                true,
                                Pass,
                                Grid,
                                NeedBcy,
                                FillPer,
                                MaxDepthM,
                                Assigned,
                                Reserved,
                                CutCells,
                                From,
                                ref Best,
                                ref BestDistance,
                                ref BestTakeM);
                        }
                    }
                }
            }

            if (!Best.HasValue || (BestTakeM <= DEPTH_EPSILON_M))
            {
                return false;
            }

            PlaceFill(Pass, Best.Value, BestTakeM);
            Assigned.TryGetValue(Best.Value, out Double Already);
            Assigned[Best.Value] = Already + BestTakeM;
            return true;
        }

        /// <summary>
        /// Keeps the nearer low that can still take soil.
        /// </summary>
        /// <param name="Cell">Candidate cell.</param>
        /// <param name="AllowNew">True when the cell is not already on the route's fill list.</param>
        /// <param name="Pass">Route being balanced.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="NeedBcy">Spread still required, in BCY.</param>
        /// <param name="FillPer">Bank cubic yards of one metre of fill.</param>
        /// <param name="MaxDepthM">Deepest one entry on a cell may be, in metres.</param>
        /// <param name="Assigned">Fill depth already placed.</param>
        /// <param name="Reserved">Fill depth owned by another route.</param>
        /// <param name="CutCells">Cells this job cuts.</param>
        /// <param name="From">Where the machine is when it still holds soil.</param>
        /// <param name="Best">Nearest cell so far.</param>
        /// <param name="BestDistance">Distance of <paramref name="Best"/>, in metres.</param>
        /// <param name="BestTakeM">Depth <paramref name="Best"/> can take, in metres.</param>
        private static void Consider
            (
            (Int32 Bx, Int32 By) Cell,
            Boolean AllowNew,
            Pass Pass,
            Grid Grid,
            Double NeedBcy,
            Double FillPer,
            Double MaxDepthM,
            Dictionary<(Int32 Bx, Int32 By), Double> Assigned,
            Dictionary<(Int32 Bx, Int32 By), Double> Reserved,
            HashSet<(Int32 Bx, Int32 By)> CutCells,
            (Double X, Double Y) From,
            ref (Int32 Bx, Int32 By)? Best,
            ref Double BestDistance,
            ref Double BestTakeM
            )
        {
            if ((Cell.Bx < 0) || (Cell.By < 0) || (Cell.Bx >= Grid.Width) || (Cell.By >= Grid.Height))
            {
                return;
            }

            if (!Grid.Valid[Cell.By, Cell.Bx])
            {
                return;
            }

            // Filling a cell this job cuts would handle the same ground twice.
            if (CutCells.Contains(Cell))
            {
                return;
            }

            if (!AllowNew && !OnFillList(Pass, Cell))
            {
                return;
            }

            Double RoomM = DesignFillM(Grid, Cell);
            Assigned.TryGetValue(Cell, out Double AssignedM);
            Reserved.TryGetValue(Cell, out Double ReservedM);
            RoomM -= AssignedM + ReservedM;
            Double HaveM = DepthOnPass(Pass, Cell);
            Double CapM = MaxDepthM - HaveM;
            Double TakeM = Math.Min(NeedBcy / FillPer, Math.Min(RoomM, CapM));
            if (TakeM <= DEPTH_EPSILON_M)
            {
                return;
            }

            (Double X, Double Y) Center = Grid.CellCenterXy(Cell.Bx, Cell.By);
            Double Dx = Center.X - From.X;
            Double Dy = Center.Y - From.Y;
            Double Distance = (Dx * Dx) + (Dy * Dy);
            if (Distance < BestDistance)
            {
                BestDistance = Distance;
                Best = Cell;
                BestTakeM = TakeM;
            }
        }

        /// <summary>
        /// Removes excess spread, farthest from the cut first, so the bowl does not leave full.
        /// </summary>
        /// <param name="Pass">Route that would spread more than it cut.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="ExcessBcy">Spread to remove, in BCY.</param>
        /// <param name="FillPer">Bank cubic yards of one metre of fill.</param>
        /// <param name="Assigned">Fill depth already placed. Updated.</param>
        /// <returns>True when some spread was removed.</returns>
        private static Boolean ShaveSpread
            (
            Pass Pass,
            Grid Grid,
            Double ExcessBcy,
            Double FillPer,
            Dictionary<(Int32 Bx, Int32 By), Double> Assigned
            )
        {
            if (Pass.FillCells.Count == 0)
            {
                return false;
            }

            (Double X, Double Y) From = Pass.CutCells.Count > 0
                ? Pass.CutEndXy
                : Pass.FillEndXy;
            Int32 FarIndex = 0;
            Double FarDistance = -1.0;
            for (Int32 Index = 0; Index < Pass.FillCells.Count; Index += 1)
            {
                (Int32 Bx, Int32 By) Cell = Pass.FillCells[Index].Cell;
                (Double X, Double Y) Center = Grid.CellCenterXy(Cell.Bx, Cell.By);
                Double Dx = Center.X - From.X;
                Double Dy = Center.Y - From.Y;
                Double Distance = (Dx * Dx) + (Dy * Dy);
                if (Distance > FarDistance)
                {
                    FarDistance = Distance;
                    FarIndex = Index;
                }
            }

            ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Pass.FillCells[FarIndex];
            Double DropM = Math.Min(Entry.DepthM, ExcessBcy / FillPer);
            if (DropM <= DEPTH_EPSILON_M)
            {
                return false;
            }

            Double KeepM = Entry.DepthM - DropM;
            if (KeepM <= DEPTH_EPSILON_M)
            {
                Pass.FillCells.RemoveAt(FarIndex);
            }
            else
            {
                Pass.FillCells[FarIndex] = (Entry.Cell, KeepM);
            }

            Assigned.TryGetValue(Entry.Cell, out Double Already);
            Assigned[Entry.Cell] = Math.Max(0.0, Already - DropM);
            return true;
        }

        /// <summary>
        /// Writes added fill onto an existing entry, or appends a new cell at the end of the spread.
        /// </summary>
        /// <param name="Pass">Route that receives the soil.</param>
        /// <param name="Cell">Cell that takes it.</param>
        /// <param name="TakeM">Depth to add, in metres.</param>
        private static void PlaceFill
            (
            Pass Pass,
            (Int32 Bx, Int32 By) Cell,
            Double TakeM
            )
        {
            for (Int32 Index = 0; Index < Pass.FillCells.Count; Index += 1)
            {
                if (Pass.FillCells[Index].Cell != Cell)
                {
                    continue;
                }

                Pass.FillCells[Index] = (Cell, Pass.FillCells[Index].DepthM + TakeM);
                return;
            }

            // The remainder is spread after the planned fill, then the route returns.
            Pass.FillCells.Add((Cell, TakeM));
        }

        /// <summary>
        /// Where the machine still holds soil: the end of the planned fill, or the end of the cut.
        /// </summary>
        /// <param name="Pass">Route.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>World point, in metres.</returns>
        private static (Double X, Double Y) SpreadFrom
            (
            Pass Pass,
            Grid Grid
            )
        {
            if (Pass.FillCells.Count > 0)
            {
                (Int32 Bx, Int32 By) Last = Pass.FillCells[Pass.FillCells.Count - 1].Cell;
                return Grid.CellCenterXy(Last.Bx, Last.By);
            }

            if (Pass.CutCells.Count > 0)
            {
                (Int32 Bx, Int32 By) Last = Pass.CutCells[Pass.CutCells.Count - 1].Cell;
                return Grid.CellCenterXy(Last.Bx, Last.By);
            }

            return Pass.FillEndXy;
        }

        /// <summary>
        /// True when the route already spreads on the cell.
        /// </summary>
        /// <param name="Pass">Route.</param>
        /// <param name="Cell">Cell to find.</param>
        /// <returns>True when the fill list contains it.</returns>
        private static Boolean OnFillList
            (
            Pass Pass,
            (Int32 Bx, Int32 By) Cell
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
            {
                if (Entry.Cell == Cell)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Sums the depth this route already spreads on one cell.
        /// </summary>
        /// <param name="Pass">Route.</param>
        /// <param name="Cell">Cell.</param>
        /// <returns>Depth in metres.</returns>
        private static Double DepthOnPass
            (
            Pass Pass,
            (Int32 Bx, Int32 By) Cell
            )
        {
            Double DepthM = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Pass.FillCells)
            {
                if (Entry.Cell == Cell)
                {
                    DepthM += Entry.DepthM;
                }
            }

            return DepthM;
        }

        /// <summary>
        /// Design fill still required on a cell before any route places soil.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Cell">Cell.</param>
        /// <returns>Metres of fill. Zero when the cell is not low.</returns>
        private static Double DesignFillM
            (
            Grid Grid,
            (Int32 Bx, Int32 By) Cell
            )
        {
            Double Existing = Grid.Existing[Cell.By, Cell.Bx];
            Double Target = Grid.Target[Cell.By, Cell.Bx];
            if (Double.IsNaN(Existing) || Double.IsNaN(Target))
            {
                return 0.0;
            }

            Double DepthM = Target - Existing;
            return DepthM > 0.0 ? DepthM : 0.0;
        }

        /// <summary>
        /// Picks the receiving route closest to the remainder.
        /// </summary>
        /// <param name="Receivers">Routes that can take the soil.</param>
        /// <param name="Orphan">One-sided remainder.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>The nearest receiver.</returns>
        private static Pass NearestReceiver
            (
            IList<Pass> Receivers,
            Pass Orphan,
            Grid Grid
            )
        {
            (Double X, Double Y) From = Centroid(Orphan, Grid);
            Pass Best = Receivers[0];
            Double BestDistance = Double.MaxValue;
            foreach (Pass Receiver in Receivers)
            {
                (Double X, Double Y) At = Centroid(Receiver, Grid);
                Double Dx = At.X - From.X;
                Double Dy = At.Y - From.Y;
                Double Distance = (Dx * Dx) + (Dy * Dy);
                if (Distance < BestDistance)
                {
                    BestDistance = Distance;
                    Best = Receiver;
                }
            }

            return Best;
        }

        /// <summary>
        /// Depth-weighted centre of a route's cut, or of its fill when it has no cut.
        /// </summary>
        /// <param name="Pass">Route.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>World point, in metres.</returns>
        private static (Double X, Double Y) Centroid
            (
            Pass Pass,
            Grid Grid
            )
        {
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells =
                Pass.CutCells.Count > 0 ? Pass.CutCells : Pass.FillCells;
            Double Weight = 0.0;
            Double X = 0.0;
            Double Y = 0.0;
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                (Double X, Double Y) Center = Grid.CellCenterXy(Entry.Cell.Bx, Entry.Cell.By);
                X += Center.X * Entry.DepthM;
                Y += Center.Y * Entry.DepthM;
                Weight += Entry.DepthM;
            }

            if (Weight <= 0.0)
            {
                return Pass.CutStartXy;
            }

            return (X / Weight, Y / Weight);
        }

        /// <summary>
        /// Sums positive depth into a cell map.
        /// </summary>
        /// <param name="Cells">Cell depths. Null is an empty map.</param>
        /// <returns>Depth by cell, in metres.</returns>
        private static Dictionary<(Int32 Bx, Int32 By), Double> DepthByCell
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells
            )
        {
            Dictionary<(Int32 Bx, Int32 By), Double> Output =
                new Dictionary<(Int32 Bx, Int32 By), Double>();
            AddDepth(Output, Cells);
            return Output;
        }

        /// <summary>
        /// Adds positive depth into a cell map.
        /// </summary>
        /// <param name="Map">Depth by cell.</param>
        /// <param name="Cells">Cell depths. Null adds nothing.</param>
        private static void AddDepth
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Map,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells
            )
        {
            if (Cells == null)
            {
                return;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                Map.TryGetValue(Entry.Cell, out Double Have);
                Map[Entry.Cell] = Have + Entry.DepthM;
            }
        }

        /// <summary>
        /// Removes a route's fill from the assigned map when the route is dropped.
        /// </summary>
        /// <param name="Map">Depth by cell.</param>
        /// <param name="Cells">Fill being dropped.</param>
        private static void SubtractDepth
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Map,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (!Map.TryGetValue(Entry.Cell, out Double Have))
                {
                    continue;
                }

                Double Left = Have - Entry.DepthM;
                if (Left <= DEPTH_EPSILON_M)
                {
                    Map.Remove(Entry.Cell);
                }
                else
                {
                    Map[Entry.Cell] = Left;
                }
            }
        }

        /// <summary>
        /// Bank volume of a cell list.
        /// </summary>
        /// <param name="Cells">Cell depths.</param>
        /// <param name="BcyPerDepthM">Bank cubic yards of one metre of depth.</param>
        /// <returns>Volume in BCY.</returns>
        private static Double Volume
            (
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double BcyPerDepthM
            )
        {
            Double Total = 0.0;
            if (Cells == null)
            {
                return Total;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                if (Entry.DepthM > 0.0)
                {
                    Total += Entry.DepthM * BcyPerDepthM;
                }
            }

            return Total;
        }
    }
}

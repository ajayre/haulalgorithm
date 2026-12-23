using System;
using System.Collections.Generic;
using System.Linq;

namespace HaulBuilder
{
    static public partial class FlowRibbonSearch
    {
        /// <summary>
        /// Draws the lanes the machine will drive for one haul and pays the haul for
        /// what those lanes sweep. The walk that found the soil is only a search. Its
        /// credit goes back first, so the ledger holds the drawn lanes and nothing else.
        /// </summary>
        /// <param name="Cut">Cells the cut walk took. Replaced by what the drawn cut sweeps.</param>
        /// <param name="Fill">Cells the fill walk took. Replaced by what the drawn fill covers.</param>
        /// <param name="CutLeft">Cut still to take.</param>
        /// <param name="FillLeft">Fill still to place.</param>
        /// <param name="Ledger">Bank yards per metre of depth, each side.</param>
        /// <param name="BowlBcy">Full bowl.</param>
        /// <param name="MaxDepthM">Deepest one pass may take.</param>
        /// <param name="BladeWidthM">Blade width in metres.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <param name="CutRuns">Drawn cut lanes, in drive order.</param>
        /// <param name="FillRuns">Drawn fill lanes, in drive order.</param>
        /// <returns>Bank cubic yards the drawn haul moves. Zero when no lane can be drawn.</returns>
        private static Double PayDrawnLanes
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill,
            Double[,] CutLeft,
            Double[,] FillLeft,
            HaulWorkLedger Ledger,
            Double BowlBcy,
            Double MaxDepthM,
            Double BladeWidthM,
            Double MinimumRadiusM,
            Grid Grid,
            ObstacleField Obstacles,
            out List<CoveragePlanner.Run> CutRuns,
            out List<CoveragePlanner.Run> FillRuns
            )
        {
            List<IReadOnlyList<(Double X, Double Y)>> CutLanes = DrawLanes(Cut, CutLeft, BladeWidthM, MinimumRadiusM, Grid);
            List<IReadOnlyList<(Double X, Double Y)>> FillLanes = DrawLanes(Fill, FillLeft, BladeWidthM, MinimumRadiusM, Grid);
            Refund(Cut, CutLeft);
            Refund(Fill, FillLeft);
            CutRuns = new List<CoveragePlanner.Run>();
            FillRuns = new List<CoveragePlanner.Run>();
            List<(Int32 Count, List<(Double X, Double Y)> Path)> CutParts;
            Double CutBcy = PayLanes(
                CutLanes, Cut, CutLeft, Ledger.CutBcyPerDepthM, BowlBcy, MaxDepthM, BladeWidthM, Grid, Obstacles, out CutParts);
            Double FillBcy = PayLanes(
                FillLanes, Fill, FillLeft, Ledger.FillBcyPerDepthM, CutBcy, MaxDepthM, BladeWidthM, Grid, Obstacles,
                out List<(Int32 Count, List<(Double X, Double Y)> Path)> FillParts);
            if ((FillBcy < CutBcy - VOLUME_TOLERANCE_BCY) && (FillBcy > VOLUME_TOLERANCE_BCY))
            {
                // The fill cannot take the whole bowl. The blade comes up sooner on the cut.
                Refund(Cut, CutLeft);
                CutBcy = PayLanes(
                    CutLanes, Cut, CutLeft, Ledger.CutBcyPerDepthM, FillBcy, MaxDepthM, BladeWidthM, Grid, Obstacles, out CutParts);
            }

            if ((Cut.Count == 0) || (Fill.Count == 0) || (CutBcy <= VOLUME_TOLERANCE_BCY) || (FillBcy <= VOLUME_TOLERANCE_BCY))
            {
                return 0.0;
            }

            Double Moved = ForceMatch(Cut, Fill, CutLeft, FillLeft, Ledger.CutBcyPerDepthM, Ledger.FillBcyPerDepthM);
            CutRuns = ToRuns(Cut, CutParts);
            FillRuns = ToRuns(Fill, FillParts);
            return Moved;
        }

        /// <summary>
        /// Pays a cluster or thin-cut haul for the lanes that will be drawn over its area.
        /// The planned cells only say where to work.
        /// </summary>
        /// <param name="Trip">Haul whose cells are not on the ledger yet. Its cells and load are replaced.</param>
        /// <param name="CutLeft">Cut still to take.</param>
        /// <param name="FillLeft">Fill still to place.</param>
        /// <param name="Ledger">Bank yards per metre of depth, each side.</param>
        /// <param name="BowlBcy">Full bowl.</param>
        /// <param name="Grid">Field grid.</param>
        /// <returns>False when nothing could be drawn. The haul and the ledger are then unchanged.</returns>
        internal static Boolean PayAreaHaul
            (
            Pass Trip,
            Double[,] CutLeft,
            Double[,] FillLeft,
            HaulWorkLedger Ledger,
            Double BowlBcy,
            Grid Grid
            )
        {
            Double BladeWidthM = SmallLoadRules.BladeWidthM > 0.0
                ? SmallLoadRules.BladeWidthM
                : Constants.DEFAULT_BLADE_WIDTH_MM / Constants.MILLIMETERS_PER_METER;
            Double MaxDepthM = Grid.MaxDepthMm / Constants.MILLIMETERS_PER_METER;
            List<IReadOnlyList<(Double X, Double Y)>> CutLanes = AreaLanes(
                CoveragePlanner.Plan(Trip.CutCells, Grid, BladeWidthM, null, Trip.FillStartXy, 0.0));
            if (CutLanes.Count == 0) return false;
            IReadOnlyList<(Double X, Double Y)> LastCut = CutLanes[CutLanes.Count - 1];
            List<IReadOnlyList<(Double X, Double Y)>> FillLanes = AreaLanes(
                CoveragePlanner.Plan(Trip.FillCells, Grid, BladeWidthM, LastCut[LastCut.Count - 1], null, 0.0));
            if (FillLanes.Count == 0) return false;
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            Double CutBcy = PayLanes(
                CutLanes, Cut, CutLeft, Ledger.CutBcyPerDepthM, BowlBcy, MaxDepthM, BladeWidthM, Grid, HaulBuilder.Obstacles.EMPTY_OBSTACLES,
                out List<(Int32 Count, List<(Double X, Double Y)> Path)> CutParts);
            Double FillBcy = PayLanes(
                FillLanes, Fill, FillLeft, Ledger.FillBcyPerDepthM, CutBcy, MaxDepthM, BladeWidthM, Grid, HaulBuilder.Obstacles.EMPTY_OBSTACLES,
                out List<(Int32 Count, List<(Double X, Double Y)> Path)> FillParts);
            if ((FillBcy < CutBcy - VOLUME_TOLERANCE_BCY) && (FillBcy > VOLUME_TOLERANCE_BCY))
            {
                Refund(Cut, CutLeft);
                CutBcy = PayLanes(
                    CutLanes, Cut, CutLeft, Ledger.CutBcyPerDepthM, FillBcy, MaxDepthM, BladeWidthM, Grid, HaulBuilder.Obstacles.EMPTY_OBSTACLES,
                    out CutParts);
            }

            if ((Cut.Count == 0) || (Fill.Count == 0) || (CutBcy <= VOLUME_TOLERANCE_BCY) || (FillBcy <= VOLUME_TOLERANCE_BCY))
            {
                Refund(Cut, CutLeft);
                Refund(Fill, FillLeft);
                return false;
            }

            Double Moved = ForceMatch(Cut, Fill, CutLeft, FillLeft, Ledger.CutBcyPerDepthM, Ledger.FillBcyPerDepthM);
            Trip.CutCells = Cut;
            Trip.FillCells = Fill;
            Trip.LoadBcy = Moved;
            WalkPath.KeepRuns(Cut, ToRuns(Cut, CutParts));
            WalkPath.KeepRuns(Fill, ToRuns(Fill, FillParts));
            return true;
        }

        /// <summary>Most times the correcting stage loads again from what its lanes missed.</summary>
        private const Int32 MAX_CORRECTING_ROUNDS = 6;

        /// <summary>Share of the planned yards a round has to move for another round to be worth it.</summary>
        private const Double CORRECTING_ROUND_GAIN = 0.10;

        /// <summary>Replaces the whole-cell credit of correcting loads with what their lanes sweep.</summary>
        /// <param name="Passes">All hauls. Loads that move nothing are removed.</param>
        /// <param name="First">Index of the first load of this round.</param>
        /// <param name="CutBefore">Cut left before the round was planned.</param>
        /// <param name="FillBefore">Fill left before the round was planned.</param>
        /// <param name="CutLeft">Cut still to take.</param>
        /// <param name="FillLeft">Fill still to place.</param>
        /// <param name="Ledger">Bank yards per metre of depth, each side.</param>
        /// <param name="BowlBcy">Full bowl.</param>
        /// <param name="MaxDepthM">Deepest one pass may take.</param>
        /// <param name="BladeWidthM">Blade width in metres.</param>
        /// <param name="MinimumRadiusM">Tightest blade-down radius, in metres.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Obstacles">Exclusion obstacles.</param>
        /// <returns>True when another round may still move useful soil.</returns>
        private static Boolean PayCorrecting
            (
            List<Pass> Passes,
            Int32 First,
            Double[,] CutBefore,
            Double[,] FillBefore,
            Double[,] CutLeft,
            Double[,] FillLeft,
            HaulWorkLedger Ledger,
            Double BowlBcy,
            Double MaxDepthM,
            Double BladeWidthM,
            Double MinimumRadiusM,
            Grid Grid,
            ObstacleField Obstacles
            )
        {
            if (Passes.Count == First) return false;
            Double PlannedBcy = 0.0;
            List<Pass> Round = Passes.GetRange(First, Passes.Count - First);
            Passes.RemoveRange(First, Round.Count);
            foreach (Pass Trip in Round)
            {
                PlannedBcy += Trip.LoadBcy;
            }

            Array.Copy(CutBefore, CutLeft, CutLeft.Length);
            Array.Copy(FillBefore, FillLeft, FillLeft.Length);

            Double PaidBcy = 0.0;
            foreach (Pass Trip in Round)
            {
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cut = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Fill = new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
                List<IReadOnlyList<(Double X, Double Y)>> CutLanes = RibbonLanes(Trip.CutCells, BladeWidthM, MinimumRadiusM, Grid);
                List<IReadOnlyList<(Double X, Double Y)>> FillLanes = RibbonLanes(Trip.FillCells, BladeWidthM, MinimumRadiusM, Grid);
                Double CutBcy = PayLanes(
                    CutLanes, Cut, CutLeft, Ledger.CutBcyPerDepthM, BowlBcy, MaxDepthM, BladeWidthM, Grid, Obstacles,
                    out List<(Int32 Count, List<(Double X, Double Y)> Path)> CutParts);
                Double FillBcy = PayLanes(
                    FillLanes, Fill, FillLeft, Ledger.FillBcyPerDepthM, CutBcy, MaxDepthM, BladeWidthM, Grid, Obstacles,
                    out List<(Int32 Count, List<(Double X, Double Y)> Path)> FillParts);
                if ((FillBcy < CutBcy - VOLUME_TOLERANCE_BCY) && (FillBcy > VOLUME_TOLERANCE_BCY))
                {
                    Refund(Cut, CutLeft);
                    CutBcy = PayLanes(
                        CutLanes, Cut, CutLeft, Ledger.CutBcyPerDepthM, FillBcy, MaxDepthM, BladeWidthM, Grid, Obstacles, out CutParts);
                }

                if ((Cut.Count == 0) || (Fill.Count == 0) || (Math.Min(CutBcy, FillBcy) < SmallestLoadBcy(MIN_CORRECTING_LOAD, BowlBcy, Ledger)))
                {
                    Refund(Cut, CutLeft);
                    Refund(Fill, FillLeft);
                    continue;
                }

                Trip.LoadBcy = ForceMatch(Cut, Fill, CutLeft, FillLeft, Ledger.CutBcyPerDepthM, Ledger.FillBcyPerDepthM);
                Trip.CutCells = Cut;
                Trip.FillCells = Fill;
                Trip.CutPieceEnds?.Clear();
                WalkPath.KeepRuns(Cut, ToRuns(Cut, CutParts));
                WalkPath.KeepRuns(Fill, ToRuns(Fill, FillParts));
                PaidBcy += Trip.LoadBcy;
                Passes.Add(Trip);
            }

            return PaidBcy > CORRECTING_ROUND_GAIN * PlannedBcy;
        }

        /// <summary>Smallest correcting load worth driving, as a share of the bowl.</summary>
        private const Double MIN_CORRECTING_LOAD = 0.15;

        private static List<IReadOnlyList<(Double X, Double Y)>> RibbonLanes
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double BladeWidthM,
            Double MinimumRadiusM,
            Grid Grid
            )
        {
            return AreaLanes(CoveragePlanner.PlanRibbon(
                Cells,
                Grid,
                BladeWidthM,
                MinimumRadiusM / (Constants.HALF_SCALE * Constants.FEET_TO_METERS)));
        }

        /// <summary>Lane polylines of a coverage plan.</summary>
        private static List<IReadOnlyList<(Double X, Double Y)>> AreaLanes
            (
            CoveragePlanner.PlanResult Plan
            )
        {
            List<IReadOnlyList<(Double X, Double Y)>> Lanes = new List<IReadOnlyList<(Double X, Double Y)>>();
            foreach (CoveragePlanner.Run Run in Plan.Runs)
            {
                if ((Run.DrivePoints != null) && (Run.DrivePoints.Count >= 2))
                {
                    Lanes.Add(Run.DrivePoints);
                }
                else if (Distance(Run.StartXy, Run.EndXy) > 0.5)
                {
                    Lanes.Add(new List<(Double X, Double Y)> { Run.StartXy, Run.EndXy });
                }
            }

            return Lanes;
        }

        /// <summary>The drivable lanes guidance would draw for these cells.</summary>
        private static List<IReadOnlyList<(Double X, Double Y)>> DrawLanes
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double[,] Remaining,
            Double BladeWidthM,
            Double MinimumRadiusM,
            Grid Grid
            )
        {
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Copy =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>(Cells);
            WalkPath.Keep(Remaining, Copy, Grid);
            CoveragePlanner.PlanResult Plan = CoveragePlanner.PlanRibbon(
                Copy,
                Grid,
                BladeWidthM,
                MinimumRadiusM / (Constants.HALF_SCALE * Constants.FEET_TO_METERS));
            List<IReadOnlyList<(Double X, Double Y)>> Lanes = new List<IReadOnlyList<(Double X, Double Y)>>();
            foreach (CoveragePlanner.Run Run in Plan.Runs)
            {
                Lanes.Add((Run.DrivePoints != null) && (Run.DrivePoints.Count >= 2)
                    ? Run.DrivePoints
                    : new List<(Double X, Double Y)> { Run.StartXy, Run.EndXy });
            }

            return Lanes;
        }

        /// <summary>Lowers or raises the ground under each lane until the quota is met.</summary>
        private static Double PayLanes
            (
            List<IReadOnlyList<(Double X, Double Y)>> Lanes,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Output,
            Double[,] Remaining,
            Double BcyPerDepthM,
            Double QuotaBcy,
            Double MaxDepthM,
            Double BladeWidthM,
            Grid Grid,
            ObstacleField Obstacles,
            out List<(Int32 Count, List<(Double X, Double Y)> Path)> Parts
            )
        {
            Parts = new List<(Int32 Count, List<(Double X, Double Y)> Path)>();
            // One sweep for the haul. Ground two of its lanes share is paid once.
            PassSweep Sweep = new PassSweep(writeRemaining: true) { StraightEdge = true };
            HashSet<(Int32 Bx, Int32 By)> Taken = new HashSet<(Int32 Bx, Int32 By)>();
            Double LeftBcy = QuotaBcy;
            foreach (IReadOnlyList<(Double X, Double Y)> Planned in Lanes)
            {
                if (LeftBcy <= VOLUME_TOLERANCE_BCY) break;
                // A straight lane is two points. In short steps the blade can start late and stop early on it.
                List<(Double X, Double Y)> Lane = InSteps(Planned, out HashSet<(Double X, Double Y)> Between);
                Int32 Before = Output.Count;
                List<(Double X, Double Y)> Path = new List<(Double X, Double Y)> { Lane[0] };
                Double DrivenM = 0.0;
                Int32 FirstPaid = -1;
                Int32 LastPaid = -1;
                for (Int32 Index = 1; Index < Lane.Count; Index += 1)
                {
                    (Double X, Double Y) From = Lane[Index - 1];
                    (Double X, Double Y) To = Lane[Index];
                    Path.Add(To);
                    DrivenM += Distance(From, To);
                    Boolean Paid = Sweep.Credit(
                        (From.X - Grid.MinX) / Grid.GridSizeM,
                        (From.Y - Grid.MinY) / Grid.GridSizeM,
                        (To.X - Grid.MinX) / Grid.GridSizeM,
                        (To.Y - Grid.MinY) / Grid.GridSizeM,
                        Remaining,
                        BcyPerDepthM,
                        MaxDepthM,
                        ref LeftBcy,
                        Taken,
                        Output,
                        null,
                        Obstacles,
                        Grid,
                        BladeWidthM,
                        preferStart: false);
                    if (Paid)
                    {
                        FirstPaid = FirstPaid < 0 ? Path.Count - 1 : FirstPaid;
                        LastPaid = Path.Count - 1;
                    }

                    // The bowl is full, or empty on a fill. The blade comes up here.
                    if ((LeftBcy <= VOLUME_TOLERANCE_BCY) && (DrivenM >= Grid.GridSizeM)) break;
                }

                // A lane over ground this haul has already taken moves nothing.
                if (Output.Count > Before)
                {
                    TrimIdleEnds(Path, FirstPaid, LastPaid, Grid.GridSizeM);
                    for (Int32 Index = Path.Count - 2; Index > 0; Index -= 1)
                    {
                        if (Between.Contains(Path[Index])) Path.RemoveAt(Index);
                    }

                    Parts.Add((Output.Count - Before, Path));
                }
            }

            return QuotaBcy - LeftBcy;
        }

        /// <summary>Longest step a lane is paid in, in metres.</summary>
        private const Double LANE_STEP_M = 1.0;

        /// <summary>Splits the long legs of a lane into short steps.</summary>
        /// <param name="Lane">Lane points in drive order.</param>
        /// <param name="Between">Points that were added. They lie on the straight between two lane points.</param>
        /// <returns>The same line with more points.</returns>
        private static List<(Double X, Double Y)> InSteps
            (
            IReadOnlyList<(Double X, Double Y)> Lane,
            out HashSet<(Double X, Double Y)> Between
            )
        {
            Between = new HashSet<(Double X, Double Y)>();
            List<(Double X, Double Y)> Points = new List<(Double X, Double Y)>(Lane.Count) { Lane[0] };
            for (Int32 Index = 1; Index < Lane.Count; Index += 1)
            {
                (Double X, Double Y) From = Lane[Index - 1];
                (Double X, Double Y) To = Lane[Index];
                Int32 Steps = (Int32)Math.Ceiling(Distance(From, To) / LANE_STEP_M);
                for (Int32 Step = 1; Step < Steps; Step += 1)
                {
                    Double Share = (Double)Step / Steps;
                    (Double X, Double Y) At = (
                        From.X + ((To.X - From.X) * Share),
                        From.Y + ((To.Y - From.Y) * Share));
                    Between.Add(At);
                    Points.Add(At);
                }

                Points.Add(To);
            }

            return Points;
        }

        /// <summary>
        /// Drops the ends of a lane that move no dirt. The blade is only down where it works.
        /// </summary>
        /// <param name="Path">Lane points in drive order. Changed in place.</param>
        /// <param name="FirstPaid">First point whose step moved dirt.</param>
        /// <param name="LastPaid">Last point whose step moved dirt.</param>
        /// <param name="KeepM">Shortest lane kept, and the room left ahead of the first dirt.</param>
        private static void TrimIdleEnds
            (
            List<(Double X, Double Y)> Path,
            Int32 FirstPaid,
            Int32 LastPaid,
            Double KeepM
            )
        {
            if (FirstPaid < 0) return;
            // A cell pays once enough of it is swept, so the blade was on it a little earlier.
            Int32 From = FirstPaid;
            Double RoomM = 0.0;
            while ((From > 0) && (RoomM < KeepM))
            {
                RoomM += Distance(Path[From - 1], Path[From]);
                From -= 1;
            }

            if (LastPaid + 1 < Path.Count)
            {
                Path.RemoveRange(LastPaid + 1, Path.Count - LastPaid - 1);
            }

            if (From > 0)
            {
                Path.RemoveRange(0, From);
            }
        }

        /// <summary>Joins each drawn path to the cells it paid for.</summary>
        private static List<CoveragePlanner.Run> ToRuns
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            List<(Int32 Count, List<(Double X, Double Y)> Path)> Parts
            )
        {
            List<CoveragePlanner.Run> Runs = new List<CoveragePlanner.Run>();
            Int32 At = 0;
            foreach ((Int32 Count, List<(Double X, Double Y)> Path) Part in Parts)
            {
                (Double X, Double Y) End = Part.Path[Part.Path.Count - 1];
                (Double X, Double Y) Back = Part.Path[Math.Max(0, Part.Path.Count - 7)];
                Double HeadingDeg = ((Math.Atan2(End.X - Back.X, End.Y - Back.Y) * Constants.DEGREES_PER_HALF_TURN / Math.PI)
                    + Constants.DEGREES_PER_TURN) % Constants.DEGREES_PER_TURN;
                Runs.Add(new CoveragePlanner.Run(
                    Cells.GetRange(At, Part.Count),
                    Part.Path[0],
                    End,
                    HeadingDeg,
                    0.0,
                    Part.Path));
                At += Part.Count;
            }

            return Runs;
        }
    }
}
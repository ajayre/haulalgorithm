using System;
using System.Collections.Generic;
using System.Linq;

using static HaulBuilder.Obstacles;

namespace HaulBuilder
{
    /// <summary>
    /// Rebuilds guidance-deferred cut/fill scraps into end-of-job haul cycles,
    /// grouping nearby work by lane/area before appending to the route.
    /// </summary>
    static public class HaulDeferredCleanupCompleter
    {
        /// <summary>Diagnostics and retained cleanup cycles.</summary>
        public sealed class Result
        {
            /// <summary>Initializes one cleanup completion result.</summary>
            /// <param name="Passes">Area-grouped cleanup cycles.</param>
            /// <param name="CutCells">Deferred cut cells consumed into the cleanup ledger.</param>
            /// <param name="FillCells">Deferred fill cells consumed into the cleanup ledger.</param>
            /// <param name="RemainingDeferred">Unpaired leftovers still needing manual cleanup.</param>
            /// <param name="AssignedCutBcy">Bank cut volume placed into cleanup cycles.</param>
            /// <param name="AssignedFillBcy">Bank fill volume placed into cleanup cycles.</param>
            public Result
                (
                List<Pass> Passes,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells,
                List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells,
                IReadOnlyList<HaulDeferredWork> RemainingDeferred,
                Double AssignedCutBcy,
                Double AssignedFillBcy
                )
            {
                this.Passes = Passes;
                this.CutCells = CutCells;
                this.FillCells = FillCells;
                this.RemainingDeferred = RemainingDeferred;
                this.AssignedCutBcy = AssignedCutBcy;
                this.AssignedFillBcy = AssignedFillBcy;
            }

            /// <summary>Gets cleanup cycles to append at end of job.</summary>
            public List<Pass> Passes { get; }

            /// <summary>Gets cut cells taken from guidance deferral into the cleanup ledger.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells { get; }

            /// <summary>Gets fill cells taken from guidance deferral into the cleanup ledger.</summary>
            public List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells { get; }

            /// <summary>Gets leftovers that could not form balanced cleanup cycles.</summary>
            public IReadOnlyList<HaulDeferredWork> RemainingDeferred { get; }

            /// <summary>Gets assigned cleanup cut volume in BCY.</summary>
            public Double AssignedCutBcy { get; }

            /// <summary>Gets assigned cleanup fill volume in BCY.</summary>
            public Double AssignedFillBcy { get; }

            /// <summary>
            /// Gets cells handed to finishing. They are not scraper routes.
            /// </summary>
            public List<FinishingCell> Finishing { get; } = new List<FinishingCell>();

            /// <summary>
            /// Gets how many passes at the end of <see cref="Passes"/> are already
            /// in serpentine order and must not be reordered.
            /// </summary>
            public Int32 OrderedTailCount { get; set; }
        }

        /// <summary>
        /// Builds area-grouped cleanup cycles from guidance-deferred pass cells.
        /// </summary>
        /// <param name="GuidancePasses">Per-pass guidance plans with short/failed omissions.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Flow">Transport flow field.</param>
        /// <param name="MaximumLoadBcy">Scraper capacity in bank cubic yards.</param>
        /// <param name="Obstacles">Optional exclusion obstacles.</param>
        /// <param name="ToleranceMm">Ledger depth tolerance.</param>
        /// <param name="TurningCircleFt">Turning circle diameter in feet. The edge may turn this tight.</param>
        /// <param name="ApproachHeadingDeg">Sweep direction, degrees from east. NaN uses the cells' long axis.</param>
        /// <returns>Cleanup cycles plus any still-unpaired deferred work.</returns>
        static public Result Complete
            (
            IReadOnlyList<LifecyclePlanner.PassPlan> GuidancePasses,
            Grid Grid,
            FlowField Flow,
            Double MaximumLoadBcy,
            ObstacleField? Obstacles = null,
            Double ToleranceMm = Constants.DEFAULT_TOLERANCE_MM,
            Double TurningCircleFt = Constants.DEFAULT_TURNING_CIRCLE_FT,
            Double ApproachHeadingDeg = Double.NaN
            )
        {
            if (GuidancePasses == null)
            {
                throw new ArgumentNullException(nameof(GuidancePasses));
            }
            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }
            if (Flow == null)
            {
                throw new ArgumentNullException(nameof(Flow));
            }

            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells =
                new List<((Int32 Bx, Int32 By) Cell, Double DepthM)>();
            foreach (LifecyclePlanner.PassPlan PassPlan in GuidancePasses)
            {
                CutCells.AddRange(PassPlan.CutShortOmittedCells);
                FillCells.AddRange(PassPlan.FillShortOmittedCells);
            }

            // A cell inside the residue line is finished. It is not a cleanup pass.
            // The grade band is that line when it is on. Otherwise this tolerance is,
            // the same one ResidueSweep uses when the band is off.
            Double FinishM = Math.Max(0.0, ToleranceMm) / Constants.MILLIMETERS_PER_METER;
            CutCells = GradeWork.OnlyPastFinishLine(CutCells, FinishM);
            FillCells = GradeWork.OnlyPastFinishLine(FillCells, FinishM);
            if ((CutCells.Count == 0) && (FillCells.Count == 0))
            {
                return new Result(
                    new List<Pass>(),
                    CutCells,
                    FillCells,
                    new List<HaulDeferredWork>(),
                    0.0,
                    0.0);
            }

            if ((CutCells.Count == 0) || (FillCells.Count == 0))
            {
                // One side cannot make a balanced haul. Sweep it if a long line fits,
                // and finish whatever cannot.
                return PackCleanup(
                    Grid, CutCells, FillCells, MaximumLoadBcy, TurningCircleFt, ApproachHeadingDeg);
            }

            // The engine's small-load scope packs scraps. A direct call keeps the ribbon search.
            if (SmallLoadRules.IsActive && (MaximumLoadBcy > 0.0))
            {
                return PackCleanup(
                    Grid, CutCells, FillCells, MaximumLoadBcy, TurningCircleFt, ApproachHeadingDeg);
            }

            HaulWorkLedger CleanupLedger = HaulWorkLedger.FromAllocatedCells(
                Grid,
                CutCells,
                FillCells,
                ToleranceMm);
            // Intent: group nearby deferred lanes into local area cycles, then accept
            // any scraps that still cannot pair as remaining manual cleanup.
            HaulOptimizationResult Optimized = FlowRibbonSearch.Optimize(
                Grid,
                Flow,
                CleanupLedger,
                HaulLaneBuilder.LaneAxis.UserHeading,
                MaximumLoadBcy,
                false,
                Obstacles ?? EMPTY_OBSTACLES,
                true,
                TurningCircleFt: TurningCircleFt);

            List<HaulDeferredWork> Remaining = Optimized.DeferredWork
                .Select(Entry => new HaulDeferredWork(
                    Entry.Kind,
                    Entry.Cell,
                    Entry.LayerIndex,
                    Entry.DepthM,
                    Entry.VolumeBcy,
                    HaulDeferredWorkReasons.GUIDANCE_SEQUENCE_FAILED))
                .ToList();
            TagCleanup(Optimized.PassResult.Passes);
            return new Result(
                Optimized.PassResult.Passes,
                CutCells,
                FillCells,
                Remaining,
                Optimized.TotalAssignedBcy,
                Optimized.TotalAssignedBcy);
        }

        /// <summary>
        /// Builds deferred entries when only one side of the scrap ledger exists.
        /// </summary>
        /// <param name="Grid">Field grid for volume conversion.</param>
        /// <param name="CutCells">Deferred cut cells.</param>
        /// <param name="FillCells">Deferred fill cells.</param>
        /// <returns>Deferred-work list for the non-empty side.</returns>
        private static IReadOnlyList<HaulDeferredWork> BuildUnpairedDeferred
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells
            )
        {
            Double CutBcyPerDepthM = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillBcyPerDepthM = CutBcyPerDepthM * Grid.Compaction;
            List<HaulDeferredWork> Output = new List<HaulDeferredWork>();
            for (Int32 Index = 0; Index < CutCells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = CutCells[Index];
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }
                Output.Add(new HaulDeferredWork(
                    HaulLaneBuilder.WorkKind.Cut,
                    Entry.Cell,
                    Index,
                    Entry.DepthM,
                    Entry.DepthM * CutBcyPerDepthM,
                    HaulDeferredWorkReasons.GUIDANCE_SEQUENCE_FAILED));
            }
            for (Int32 Index = 0; Index < FillCells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = FillCells[Index];
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }
                Output.Add(new HaulDeferredWork(
                    HaulLaneBuilder.WorkKind.Fill,
                    Entry.Cell,
                    Index,
                    Entry.DepthM,
                    Entry.DepthM * FillBcyPerDepthM,
                    HaulDeferredWorkReasons.GUIDANCE_SEQUENCE_FAILED));
            }
            return Output;
        }

        /// <summary>
        /// Packs deferred cut and fill into nearest-neighbour trips instead of one ribbon per scrap.
        /// </summary>
        /// <param name="Grid">Field grid.</param>
        /// <param name="CutCells">Deferred cut cells.</param>
        /// <param name="FillCells">Deferred fill cells.</param>
        /// <param name="MaximumLoadBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="TurningCircleFt">Turning diameter in feet. Reach defaults from this.</param>
        /// <param name="ApproachHeadingDeg">Sweep direction, degrees from east. NaN uses the cells' long axis.</param>
        /// <returns>Cleanup cycles plus any scraps that still could not be paired.</returns>
        private static Result PackCleanup
            (
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> CutCells,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> FillCells,
            Double MaximumLoadBcy,
            Double TurningCircleFt,
            Double ApproachHeadingDeg
            )
        {
            Double ReachM = SmallLoadRules.ReachMetres(
                SmallLoadRules.MultiPassReachFt,
                TurningCircleFt);
            // Sub-band scraps are not a scraper haul. The caller still strips them off the published trips.
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PackCut = GradeWork.OnlyScraper(CutCells);
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> PackFill = GradeWork.OnlyScraper(FillCells);
            LeftoverPacker.CellPackResult Packed = LeftoverPacker.PackCells(
                Grid,
                PackCut,
                PackFill,
                MaximumLoadBcy,
                ReachM);
            if ((Packed.UnusedCut.Count > 0) || (Packed.UnusedFill.Count > 0))
            {
                LeftoverPacker.CellPackResult Again = LeftoverPacker.PackCells(
                    Grid,
                    Packed.UnusedCut,
                    Packed.UnusedFill,
                    MaximumLoadBcy,
                    ReachM);
                Packed.Passes.AddRange(Again.Passes);
                Packed = new LeftoverPacker.CellPackResult(
                    Packed.Passes,
                    Packed.AssignedCutBcy + Again.AssignedCutBcy,
                    Again.UnusedCut,
                    Again.UnusedFill);
            }

            Double RadiusM = SmallLoadRules.TurningRadiusM;
            CleanupSweeps.Outcome Swept = CleanupSweeps.Build(
                Grid,
                Packed.UnusedCut,
                Packed.UnusedFill,
                ApproachHeadingDeg,
                RadiusM,
                Math.Max(Grid.GridSizeM, 0.5),
                SmallLoadRules.MaxCleanupSweeps,
                MaximumLoadBcy);
            Int32 SweepCount = Swept.Passes.Count;
            Packed.Passes.AddRange(Swept.Passes);
            TagCleanup(Packed.Passes);
            Result Built = new Result(
                Packed.Passes,
                CutCells,
                FillCells,
                new List<HaulDeferredWork>(),
                Packed.AssignedCutBcy,
                Packed.AssignedCutBcy);
            Built.Finishing.AddRange(Swept.Finishing);
            Built.OrderedTailCount = SweepCount;
            return Built;
        }

        /// <summary>
        /// Records cell depth the packer could not put on a balanced trip.
        /// </summary>
        /// <param name="Output">Deferred list being filled.</param>
        /// <param name="Kind">Cut or fill.</param>
        /// <param name="Cells">Depth that stayed off every trip.</param>
        /// <param name="BcyPerDepthM">Bank cubic yards per metre of depth for this side.</param>
        private static void AppendUnused
            (
            List<HaulDeferredWork> Output,
            HaulLaneBuilder.WorkKind Kind,
            IReadOnlyList<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells,
            Double BcyPerDepthM
            )
        {
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                if (Entry.DepthM <= 0.0)
                {
                    continue;
                }

                Output.Add(new HaulDeferredWork(
                    Kind,
                    Entry.Cell,
                    Index,
                    Entry.DepthM,
                    Entry.DepthM * BcyPerDepthM,
                    HaulDeferredWorkReasons.GUIDANCE_SEQUENCE_FAILED));
            }
        }

        /// <summary>
        /// Marks cleanup cycles so a balance warning does not call them flow.
        /// </summary>
        /// <param name="Passes">Cycles built from deferred scraps.</param>
        private static void TagCleanup
            (
            List<Pass> Passes
            )
        {
            foreach (Pass Pass in Passes)
            {
                if (Pass.SoilSource == RouteSoilSource.Unspecified)
                {
                    Pass.SoilSource = RouteSoilSource.Cleanup;
                }
            }
        }
    }
}

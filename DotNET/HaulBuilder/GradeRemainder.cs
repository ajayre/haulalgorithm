using System;
using System.Collections.Generic;

namespace HaulBuilder
{
    /// <summary>
    /// Splits what the scraper did not haul into land-plane work and residue.
    /// A remainder inside the grade tolerance is the land plane. A remainder
    /// outside it, on no published haul, was never planned.
    /// </summary>
    public static class GradeRemainder
    {
        /// <summary>
        /// The two leftovers, measured against the design surface.
        /// </summary>
        public sealed class Report
        {
            /// <summary>
            /// Initializes the report.
            /// </summary>
            /// <param name="LandPlaneCutBcy">Cut left inside the tolerance.</param>
            /// <param name="LandPlaneFillBcy">Fill left inside the tolerance.</param>
            /// <param name="LandPlaneCells">Cells with some remainder inside the tolerance.</param>
            /// <param name="MaxDeviationMm">Largest remaining deviation, in millimetres.</param>
            /// <param name="ResidueCutBcy">Cut left outside the tolerance and not on a haul.</param>
            /// <param name="ResidueFillBcy">Fill left outside the tolerance and not on a haul.</param>
            /// <param name="ResidueCells">Cells that still need a scraper and were not planned.</param>
            public Report
                (
                Double LandPlaneCutBcy,
                Double LandPlaneFillBcy,
                Int32 LandPlaneCells,
                Double MaxDeviationMm,
                Double ResidueCutBcy,
                Double ResidueFillBcy,
                Int32 ResidueCells
                )
            {
                this.LandPlaneCutBcy = LandPlaneCutBcy;
                this.LandPlaneFillBcy = LandPlaneFillBcy;
                this.LandPlaneCells = LandPlaneCells;
                this.MaxDeviationMm = MaxDeviationMm;
                this.ResidueCutBcy = ResidueCutBcy;
                this.ResidueFillBcy = ResidueFillBcy;
                this.ResidueCells = ResidueCells;
            }

            /// <summary>Gets land-plane cut, in bank cubic yards.</summary>
            public Double LandPlaneCutBcy { get; }

            /// <summary>Gets land-plane fill, in bank cubic yards.</summary>
            public Double LandPlaneFillBcy { get; }

            /// <summary>Gets how many cells still hold a within-tolerance remainder.</summary>
            public Int32 LandPlaneCells { get; }

            /// <summary>Gets the largest remaining deviation, in millimetres.</summary>
            public Double MaxDeviationMm { get; }

            /// <summary>Gets unplanned scraper cut, in bank cubic yards.</summary>
            public Double ResidueCutBcy { get; }

            /// <summary>Gets unplanned scraper fill, in bank cubic yards.</summary>
            public Double ResidueFillBcy { get; }

            /// <summary>Gets how many cells still need a scraper and were not planned.</summary>
            public Int32 ResidueCells { get; }
        }

        /// <summary>
        /// Measures the design minus every published scraper haul.
        /// A finishing pass is the land plane, so its cells are not scraper work.
        /// </summary>
        /// <param name="Grid">Design grid.</param>
        /// <param name="Passes">Published hauls.</param>
        /// <param name="GradeToleranceMm">Band, in millimetres. A remainder inside it is the land plane.</param>
        /// <returns>The land-plane and residue totals.</returns>
        public static Report Measure
            (
            Grid Grid,
            IReadOnlyList<Pass> Passes,
            Double GradeToleranceMm
            )
        {
            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            Double BandM = GradeToleranceMm > 0.0 ? GradeToleranceMm / 1000.0 : 0.0;
            Double CutPer = Grid.AreaM2 * Constants.M3_TO_CY;
            Double FillPer = CutPer * (Grid.Compaction > 0.0 ? Grid.Compaction : 1.0);
            Dictionary<(Int32 Bx, Int32 By), Double> HauledCut = new Dictionary<(Int32, Int32), Double>();
            Dictionary<(Int32 Bx, Int32 By), Double> HauledFill = new Dictionary<(Int32, Int32), Double>();
            if (Passes != null)
            {
                foreach (Pass Pass in Passes)
                {
                    if ((Pass == null) || Pass.Finishing)
                    {
                        continue;
                    }

                    Add(HauledCut, Pass.CutCells);
                    Add(HauledFill, Pass.FillCells);
                }
            }

            Double PlaneCut = 0.0;
            Double PlaneFill = 0.0;
            Int32 PlaneCells = 0;
            Double ResidueCut = 0.0;
            Double ResidueFill = 0.0;
            Int32 ResidueCells = 0;
            Double MaxMm = 0.0;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    Double Delta = Grid.Existing[By, Bx] - Grid.Target[By, Bx];
                    Double DesignCut = Delta > 0.0 ? Delta : 0.0;
                    Double DesignFill = Delta < 0.0 ? -Delta : 0.0;
                    HauledCut.TryGetValue((Bx, By), out Double TookCut);
                    HauledFill.TryGetValue((Bx, By), out Double TookFill);
                    Double LeftCut = DesignCut - TookCut;
                    Double LeftFill = DesignFill - TookFill;
                    if (LeftCut < 0.0)
                    {
                        LeftCut = 0.0;
                    }

                    if (LeftFill < 0.0)
                    {
                        LeftFill = 0.0;
                    }

                    // A road cell is judged on the road tolerance. The grade band stays on open field.
                    Double CellBand = BandM;
                    if (SmallLoadRules.IsRoadCell(By, Bx) && (SmallLoadRules.RoadToleranceM > 0.0))
                    {
                        CellBand = SmallLoadRules.RoadToleranceM;
                    }

                    // Inside the band the land plane finishes the cell. Outside it, nobody hauled it.
                    Boolean CutResidue = LeftCut > CellBand;
                    Boolean FillResidue = LeftFill > CellBand;
                    if (CutResidue || FillResidue)
                    {
                        ResidueCells += 1;
                        if (CutResidue)
                        {
                            ResidueCut += LeftCut * CutPer;
                        }
                        else if (LeftCut > 0.0)
                        {
                            PlaneCut += LeftCut * CutPer;
                        }

                        if (FillResidue)
                        {
                            ResidueFill += LeftFill * FillPer;
                        }
                        else if (LeftFill > 0.0)
                        {
                            PlaneFill += LeftFill * FillPer;
                        }

                        continue;
                    }

                    if ((LeftCut <= 0.0) && (LeftFill <= 0.0))
                    {
                        continue;
                    }

                    Double DeviationMm = Math.Max(LeftCut, LeftFill) * 1000.0;
                    if (DeviationMm > MaxMm)
                    {
                        // The land-plane deviation has to stay inside the grade tolerance.
                        MaxMm = DeviationMm;
                    }

                    PlaneCells += 1;
                    PlaneCut += LeftCut * CutPer;
                    PlaneFill += LeftFill * FillPer;
                }
            }

            return new Report(PlaneCut, PlaneFill, PlaneCells, MaxMm, ResidueCut, ResidueFill, ResidueCells);
        }

        /// <summary>
        /// Adds a haul's cells into a depth map. A second visit stacks.
        /// </summary>
        /// <param name="Into">Depth already hauled, by cell.</param>
        /// <param name="Cells">Cells on one haul.</param>
        private static void Add
            (
            Dictionary<(Int32 Bx, Int32 By), Double> Into,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)> Cells
            )
        {
            if (Cells == null)
            {
                return;
            }

            foreach (((Int32 Bx, Int32 By) Cell, Double DepthM) Entry in Cells)
            {
                Into.TryGetValue(Entry.Cell, out Double Have);
                Into[Entry.Cell] = Have + Entry.DepthM;
            }
        }
    }
}

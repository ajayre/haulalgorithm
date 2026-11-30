using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Writes the predicted end-of-plan surface, one AGD row per grid cell.
    /// The proposed elevation is the design target. The existing elevation is
    /// the ground after the published scraper hauls.
    /// </summary>
    public static class PlanSurface
    {
        /// <summary>
        /// Writes the surface next to the plan report.
        /// </summary>
        /// <param name="Path">AGD path to create.</param>
        /// <param name="Grid">Design grid. Cell centres are converted back to latitude and longitude.</param>
        /// <param name="Passes">Published hauls. A finishing pass is the land plane, not a scraper cut.</param>
        /// <param name="GradeToleranceMm">Band in millimetres. A remainder inside it is the land plane.</param>
        public static void WriteAgd
            (
            String Path,
            Grid Grid,
            IReadOnlyList<Pass> Passes,
            Double GradeToleranceMm
            )
        {
            WriteAgd(Path, Grid, Passes, GradeToleranceMm, null);
        }

        /// <summary>
        /// Writes the surface, with the source benchmark rows copied above the grid.
        /// </summary>
        /// <param name="Path">AGD path to create.</param>
        /// <param name="Grid">Design grid. Cell centres are converted back to latitude and longitude.</param>
        /// <param name="Passes">Published hauls. A finishing pass is the land plane, not a scraper cut.</param>
        /// <param name="GradeToleranceMm">Band in millimetres. A remainder inside it is the land plane.</param>
        /// <param name="SourceAgd">Source AGD. Rows coded 0MB, 0BM1, 0BM2, and 0BM3 are copied first.</param>
        public static void WriteAgd
            (
            String Path,
            Grid Grid,
            IReadOnlyList<Pass> Passes,
            Double GradeToleranceMm,
            String SourceAgd
            )
        {
            if (String.IsNullOrWhiteSpace(Path))
            {
                throw new ArgumentException("An AGD path is required.", nameof(Path));
            }

            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            Double BandM = GradeToleranceMm > 0.0 ? GradeToleranceMm / 1000.0 : 0.0;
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

            StringBuilder Text = new StringBuilder();
            Text.AppendLine("Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments ");
            AppendBenchmarks(Text, SourceAgd);
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    Double Target = Grid.Target[By, Bx];
                    HauledCut.TryGetValue((Bx, By), out Double TookCut);
                    HauledFill.TryGetValue((Bx, By), out Double TookFill);
                    // Cut lowers the ground. Fill raises it. Both depths are thicknesses.
                    Double Predicted = Grid.Existing[By, Bx] - TookCut + TookFill;
                    Double Delta = Grid.Existing[By, Bx] - Target;
                    Double LeftCut = (Delta > 0.0 ? Delta : 0.0) - TookCut;
                    Double LeftFill = (Delta < 0.0 ? -Delta : 0.0) - TookFill;
                    if (LeftCut < 0.0)
                    {
                        LeftCut = 0.0;
                    }

                    if (LeftFill < 0.0)
                    {
                        LeftFill = 0.0;
                    }

                    Double Left = Math.Max(LeftCut, LeftFill);
                    Double CellBand = BandM;
                    if (SmallLoadRules.IsRoadCell(By, Bx) && (SmallLoadRules.RoadToleranceM > 0.0))
                    {
                        CellBand = SmallLoadRules.RoadToleranceM;
                    }

                    String Status = Left > CellBand
                        ? "residue not planned"
                        : (Left > 1e-4 ? "land plane" : "scraper-done");
                    (Double Lat, Double Lon) At = Agd.LatLonFromUtm(
                        Grid.CenterX[By, Bx],
                        Grid.CenterY[By, Bx],
                        Grid.Zone,
                        Grid.IsNorthern);
                    // CutFill matches the source files: proposed minus existing.
                    Double CutFill = Target - Predicted;
                    Text.AppendLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0:F8}, {1:F8}, {2:F3}, {3:F3}, {4:F3}, 3GRD, {5}",
                        At.Lat,
                        At.Lon,
                        Predicted,
                        Target,
                        CutFill,
                        Status));
                }
            }

            File.WriteAllText(Path, Text.ToString(), Encoding.UTF8);
        }

        /// <summary>
        /// Copies the benchmark rows from the source AGD. Missing file or missing codes add nothing.
        /// </summary>
        /// <param name="Text">Surface being written.</param>
        /// <param name="SourceAgd">Source AGD path. Null skips the copy.</param>
        private static void AppendBenchmarks
            (
            StringBuilder Text,
            String SourceAgd
            )
        {
            if (String.IsNullOrWhiteSpace(SourceAgd) || !File.Exists(SourceAgd))
            {
                return;
            }

            foreach (String Line in File.ReadLines(SourceAgd))
            {
                String[] Parts = Line.Split(',');
                if (Parts.Length < 6)
                {
                    continue;
                }

                String Code = Parts[5].Trim();
                if ((Code == "0MB") || (Code == "0BM1") || (Code == "0BM2") || (Code == "0BM3"))
                {
                    Text.AppendLine(Line.TrimEnd());
                }
            }
        }

        /// <summary>
        /// Adds a haul's cells into a depth map. A second visit stacks.
        /// </summary>
        /// <param name="Into">Depth already hauled.</param>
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

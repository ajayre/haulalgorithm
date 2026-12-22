using System.Diagnostics;
using System.Globalization;
using System.Text;

using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// Measures how much of each haul cell a blade pass really sweeps.
    /// It does not change a plan, a threshold in the library, or a published file.
    /// Geometry is a straight or curved strip on an 8.5 ft grid. Field mode
    /// re-scores lanes the planner already published.
    /// </summary>
    internal static partial class BladeCoverageMeasure
    {
        /// <summary>Blade width used by the library default, in millimetres.</summary>
        private const Double BLADE_MM = 2590.8;

        /// <summary>Bank cubic yards in one cubic metre. Same constant as the volume report.</summary>
        private const Double M3_TO_CY = 1.30795061931439;

        /// <summary>Samples along one cell edge when a lane fraction is measured.</summary>
        private const Int32 CELL_SAMPLES = 32;

        /// <summary>Samples along one cell edge in the pure geometry model.</summary>
        private const Int32 GEOM_SAMPLES = 24;

        /// <summary>How many phases, in each grid direction, the straight-strip model averages.</summary>
        private const Int32 GEOM_PHASES = 16;

        /// <summary>Cells on a side of the geometry window. The strip is kept clear of the rim.</summary>
        private const Int32 GEOM_WINDOW = 12;

        /// <summary>A step longer than this starts another lane. Guidance samples are about half a metre.</summary>
        private const Double LANE_GAP_M = 5.0;

        /// <summary>Minimum turning radius: half of the 45 ft turning circle.</summary>
        private const Double MIN_RADIUS_M = 45.0 * 0.5 * 0.3048;

        /// <summary>
        /// Thresholds that are re-scored. 0.23 is the share the footprint accepts
        /// (the named 0.25 minus the 0.02 slack). 0.25 is the named constant.
        /// </summary>
        private static readonly Double[] Thresholds =
        {
            0.10, 0.20, 0.23, 0.25, 0.30, 0.40, 0.50, 0.60, 0.70,
        };

        /// <summary>
        /// Writes the straight-strip, symmetry, and curved-strip tables.
        /// </summary>
        /// <param name="Args">Flags: <c>--out</c>, optional <c>--heading-best</c>.</param>
        /// <returns>Zero when the tables pass the axis check and the symmetry check.</returns>
        public static Int32 Geometry
            (
            String[] Args
            )
        {
            String OutPath = Required(Args, "--out");
            String? BestPath = Optional(Args, "--heading-best");
            if (String.IsNullOrWhiteSpace(BestPath))
            {
                String? Folder = Path.GetDirectoryName(Path.GetFullPath(OutPath));
                BestPath = Path.Combine(String.IsNullOrEmpty(Folder) ? "." : Folder, "heading-best.txt");
            }

            Double Cell = BLADE_MM / 1000.0;
            Double Half = Cell * 0.5;
            Stopwatch Clock = Stopwatch.StartNew();
            StringBuilder Text = new StringBuilder();
            Text.AppendLine("blade_mm=" + BLADE_MM.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("cell_m=" + Cell.ToString("0.0000", CultureInfo.InvariantCulture));
            Text.AppendLine("cell_equals_blade=yes");
            Text.AppendLine("geom_samples=" + GEOM_SAMPLES.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("phases=" + GEOM_PHASES.ToString(CultureInfo.InvariantCulture) + "x" + GEOM_PHASES.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("window_cells=" + GEOM_WINDOW.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("headings=0 to 45 inclusive, 1 degree. Square-grid symmetry maps every other heading onto this range.");
            if (!AxisCheck(Cell, Half, Text))
            {
                WriteText(OutPath, Text.ToString());
                Console.Error.WriteLine("Axis check failed. See " + OutPath);
                return 1;
            }

            GeomTable Straight = ModelStraight(Cell, Half);
            WriteStraight(Text, Straight);
            if (!SymmetryCheck(Cell, Half, Text))
            {
                WriteText(OutPath, Text.ToString());
                Console.Error.WriteLine("Symmetry check failed. See " + OutPath);
                return 1;
            }

            WriteBest(Text, Straight, BestPath);
            Double[] Radii =
            {
                MIN_RADIUS_M, 10.0, 15.0, 20.0, 30.0, 50.0, 100.0,
            };
            Text.AppendLine();
            Text.AppendLine("curved strips. Arc turn is at most 60 degrees and at most 12 cells long, so a tight radius stays a corner rather than a spiral.");
            Text.AppendLine("radius_m threshold ratio spatial_rms area_rms");
            foreach (Double Radius in Radii)
            {
                GeomRow[] Rows = ModelArc(Cell, Half, Radius);
                for (Int32 T = 0; T < Thresholds.Length; T += 1)
                {
                    Text.AppendLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0,8:0.00} {1,6:0.00} {2,8:0.000} {3,8:0.000} {4,8:0.000}",
                        Radius,
                        Thresholds[T] * 100.0,
                        Rows[T].Ratio,
                        Rows[T].SpatialRms,
                        Rows[T].AreaRms));
                }

                Int32 Best = BestIndex(Rows);
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "radius {0:0.00} m best {1:0}% spatial_rms {2:0.000} ratio {3:0.000} fractional_spatial {4:0.000}",
                    Radius,
                    Thresholds[Best] * 100.0,
                    Rows[Best].SpatialRms,
                    Rows[Best].Ratio,
                    Rows[0].FractionalSpatial));
            }

            Clock.Stop();
            Text.AppendLine("seconds=" + Clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture));
            WriteText(OutPath, Text.ToString());
            Console.WriteLine("Wrote " + Path.GetFullPath(OutPath));
            Console.WriteLine("Wrote " + Path.GetFullPath(BestPath));
            return 0;
        }

        /// <summary>
        /// Re-scores one published plan and writes <c>blade-coverage.txt</c>.
        /// The result's hauls, hours, and guidance points are only read.
        /// </summary>
        /// <param name="Result">Finished plan.</param>
        /// <param name="AgdPath">Source survey, used for the 2 ft points.</param>
        /// <param name="OutDir">Directory that already holds the summary.</param>
        /// <param name="HeadingBestPath">Per-degree threshold file from <see cref="Geometry"/>. Null runs without a heading-aware rule.</param>
        /// <param name="ImageDir">Folder for the PNG figures. Null skips pictures.</param>
        /// <param name="FieldName">Short name used in picture titles and file names.</param>
        public static void Write
            (
            HaulBuilderResult Result,
            String AgdPath,
            String OutDir,
            String? HeadingBestPath,
            String? ImageDir = null,
            String? FieldName = null
            )
        {
            if ((Result.Grid == null) || (Result.Route == null))
            {
                File.WriteAllText(
                    Path.Combine(OutDir, "blade-coverage.txt"),
                    "No grid or no route.\r\n",
                    new UTF8Encoding(false));
                return;
            }

            Double[]? Best = null;
            if (!String.IsNullOrWhiteSpace(HeadingBestPath) && File.Exists(HeadingBestPath))
            {
                Best = ReadBest(HeadingBestPath);
            }

            Stopwatch Clock = Stopwatch.StartNew();
            Grid Grid = Result.Grid;
            Double Cell = Grid.GridSizeM;
            Double Half = (Result.Options?.BladeWidthMm ?? BLADE_MM) / 1000.0 * 0.5;
            List<Lane> Lanes = BuildLanes(Result, Grid);
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> Credit = CreditDepths(Result);
            HashSet<(Int32 Bx, Int32 By)> AnyCredit = new HashSet<(Int32 Bx, Int32 By)>();
            foreach ((Int32 Pass, Int32 Bx, Int32 By, Boolean Cut) Key in Credit.Keys)
            {
                AnyCredit.Add((Key.Bx, Key.By));
            }

            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Int32> Owner =
                new Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Int32>();
            AssignOwners(Lanes, Grid, Credit, Owner);
            List<Hit>[] Hits = RasterHits(Lanes, Grid, Half, Credit, Owner);
            Double Check = RasterCheck(Lanes, Grid, Half, Hits);
            AgdField Field = Agd.Parse(AgdPath);
            (Double EastM, Double NorthM) Space = LatticeSpacing(Field.Points);
            Double PointArea = Space.EastM * Space.NorthM;
            StringBuilder Text = new StringBuilder();
            Text.AppendLine("measurement=published lanes re-scored. The planner was not run again and no library threshold was changed.");
            Text.AppendLine("blade_half_m=" + Half.ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("cell_m=" + Cell.ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("cell_samples=" + CELL_SAMPLES.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("raster_check_mean_abs_df=" + Check.ToString("0.0000", CultureInfo.InvariantCulture));
            Text.AppendLine("point_spacing_ft=" + (Space.EastM / 0.3048).ToString("0.0000", CultureInfo.InvariantCulture)
                + " x " + (Space.NorthM / 0.3048).ToString("0.0000", CultureInfo.InvariantCulture));
            Text.AppendLine("point_area_m2=" + PointArea.ToString("0.0000", CultureInfo.InvariantCulture));
            WriteSide(Text, Result);
            WriteLaneMix(Text, Lanes);
            WritePlanHistogram(Text, Hits, AnyCredit, Cell);
            ScoreField(Text, Result, Field, Grid, Lanes, Hits, Half, PointArea, Best);
            Clock.Stop();
            Text.AppendLine("measure_seconds=" + Clock.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture));
            String PathOut = Path.Combine(OutDir, "blade-coverage.txt");
            File.WriteAllText(PathOut, Text.ToString(), new UTF8Encoding(false));
            Console.WriteLine("Wrote " + PathOut);
            if (!String.IsNullOrWhiteSpace(ImageDir))
            {
                // Pictures use the lanes just scored. They do not go back into the plan.
                DrawPictures(Field, Grid, Lanes, Hits, Half, ImageDir, FieldName ?? "field", OutDir);
            }
        }

        /// <summary>One published blade-down polyline.</summary>
        private sealed class Lane
        {
            /// <summary>Zero-based pass index.</summary>
            public Int32 PassIndex;

            /// <summary>True for cut, false for fill. Grade lanes are marked <see cref="Grade"/>.</summary>
            public Boolean Cut;

            /// <summary>True when the lane is a grade pass and carries no cut or fill depth.</summary>
            public Boolean Grade;

            /// <summary>Polyline eastings, in metres.</summary>
            public Double[] X = Array.Empty<Double>();

            /// <summary>Polyline northings, in metres.</summary>
            public Double[] Y = Array.Empty<Double>();

            /// <summary>Length in metres.</summary>
            public Double LengthM;

            /// <summary>Mean recorded depth of the cells assigned to this lane, in metres. Zero when none are.</summary>
            public Double MeanDepthM;

            /// <summary>Blade-down length in each 5° bin of heading folded into 0–45°.</summary>
            public Double[] HeadingBins = new Double[9];

            /// <summary>Blade-down length in curvature bins: under 8, 8–15, 15–30, 30–60, 60–120, 120 m and straighter.</summary>
            public Double[] CurveBins = new Double[6];
        }

        /// <summary>One cell a lane sweeps or is credited with.</summary>
        private struct Hit
        {
            /// <summary>Lane index.</summary>
            public Int32 Lane;

            /// <summary>Cell column.</summary>
            public Int32 Bx;

            /// <summary>Cell row.</summary>
            public Int32 By;

            /// <summary>Exact swept fraction of this cell by this lane, from 0 to 1.</summary>
            public Double Fraction;

            /// <summary>Depth in metres. Recorded depth when this lane owns the credit, otherwise the lane mean.</summary>
            public Double DepthM;

            /// <summary>True when this is a cut.</summary>
            public Boolean Cut;

            /// <summary>True when the published plan lists this cell on this pass and this lane owns it.</summary>
            public Boolean Credited;

            /// <summary>Heading of the nearest centreline segment, folded into 0–45°.</summary>
            public Double HeadingDeg;
        }

        /// <summary>Pooled geometry for one threshold.</summary>
        private struct GeomRow
        {
            /// <summary>Credited cell area divided by swept area.</summary>
            public Double Ratio;

            /// <summary>RMS of the within-cell coverage miss. One means a full cell wrong.</summary>
            public Double SpatialRms;

            /// <summary>RMS of (credited fraction − swept fraction) with one number per cell.</summary>
            public Double AreaRms;

            /// <summary>Within-cell RMS of the fractional rule. Same for every threshold row of a heading.</summary>
            public Double FractionalSpatial;

            /// <summary>Cells that the strip touched.</summary>
            public Double Touched;
        }

        /// <summary>Straight-strip results for every heading and threshold.</summary>
        private sealed class GeomTable
        {
            /// <summary>Rows[heading degree 0..45, threshold index].</summary>
            public GeomRow[,] Rows = new GeomRow[46, Thresholds.Length];

            /// <summary>Worst spatial RMS of each threshold, and the heading where it happens.</summary>
            public Double[] WorstRms = new Double[Thresholds.Length];

            /// <summary>Heading, in degrees, of <see cref="WorstRms"/>.</summary>
            public Int32[] WorstHeading = new Int32[Thresholds.Length];

            /// <summary>Mean spatial RMS across headings.</summary>
            public Double[] MeanRms = new Double[Thresholds.Length];

            /// <summary>Mean area ratio across headings.</summary>
            public Double[] MeanRatio = new Double[Thresholds.Length];
        }

        /// <summary>
        /// Checks a blade that sits on one row of cells, and a blade that splits two rows.
        /// The first must credit exactly the swept area at every threshold. The second
        /// must double the area at 30% and drop both cells at 70%.
        /// </summary>
        /// <param name="Cell">Cell side, equal to the blade width, in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Text">Report being built.</param>
        /// <returns>True when both cases match the closed form.</returns>
        private static Boolean AxisCheck
            (
            Double Cell,
            Double Half,
            StringBuilder Text
            )
        {
            // The strip centreline runs east along the middle of row 2.
            GeomRow[] OnCentre = OneStrip(Cell, Half, 0.0, Cell * 6.0, Cell * 2.5);
            GeomRow[] Split = OneStrip(Cell, Half, 0.0, Cell * 6.0, Cell * 3.0);
            Text.AppendLine("axis_check centre_row ratio_at_23=" + OnCentre[2].Ratio.ToString("0.000", CultureInfo.InvariantCulture)
                + " ratio_at_50=" + OnCentre[6].Ratio.ToString("0.000", CultureInfo.InvariantCulture)
                + " spatial_at_50=" + OnCentre[6].SpatialRms.ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("axis_check split_row ratio_at_30=" + Split[4].Ratio.ToString("0.000", CultureInfo.InvariantCulture)
                + " ratio_at_50=" + Split[6].Ratio.ToString("0.000", CultureInfo.InvariantCulture)
                + " ratio_at_70=" + Split[8].Ratio.ToString("0.000", CultureInfo.InvariantCulture));
            Boolean CentreOk = (OnCentre[2].Ratio > 0.98) && (OnCentre[2].Ratio < 1.02)
                && (OnCentre[6].SpatialRms < 0.02);
            // Each of the two cells is half swept. 30% and 50% take both (ratio 2). 70% takes neither (ratio 0).
            Boolean SplitOk = (Split[4].Ratio > 1.90) && (Split[4].Ratio < 2.10)
                && (Split[6].Ratio > 1.90) && (Split[6].Ratio < 2.10)
                && (Split[8].Ratio < 0.05);
            Text.AppendLine(CentreOk && SplitOk ? "axis_check=pass" : "axis_check=FAIL");
            return CentreOk && SplitOk;
        }

        /// <summary>
        /// One infinite strip, one placement. Used by the axis check.
        /// </summary>
        /// <param name="Cell">Cell side in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Theta">Direction of the strip, radians from east.</param>
        /// <param name="Ox">A point on the centreline, easting.</param>
        /// <param name="Oy">A point on the centreline, northing.</param>
        /// <returns>One row per threshold.</returns>
        private static GeomRow[] OneStrip
            (
            Double Cell,
            Double Half,
            Double Theta,
            Double Ox,
            Double Oy
            )
        {
            Double[] Swept = new Double[Thresholds.Length];
            Double[] Flag = new Double[Thresholds.Length];
            Double[] AreaSq = new Double[Thresholds.Length];
            Double[] Spatial = new Double[Thresholds.Length];
            Double[] Touch = new Double[Thresholds.Length];
            Double Fractional = 0.0;
            AccumulateStraight(Cell, Half, Theta, Ox, Oy, GEOM_WINDOW, GEOM_SAMPLES, Swept, Flag, AreaSq, Spatial, Touch, ref Fractional);
            return FinishRows(Swept, Flag, AreaSq, Spatial, Touch, Fractional);
        }

        /// <summary>
        /// Averages the straight strip over headings 0°–45° and a grid of offsets.
        /// </summary>
        /// <param name="Cell">Cell side in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <returns>The table.</returns>
        private static GeomTable ModelStraight
            (
            Double Cell,
            Double Half
            )
        {
            GeomTable Table = new GeomTable();
            for (Int32 Deg = 0; Deg <= 45; Deg += 1)
            {
                Double[] Swept = new Double[Thresholds.Length];
                Double[] Flag = new Double[Thresholds.Length];
                Double[] AreaSq = new Double[Thresholds.Length];
                Double[] Spatial = new Double[Thresholds.Length];
                Double[] Touch = new Double[Thresholds.Length];
                Double Fractional = 0.0;
                Double Theta = Deg * Math.PI / 180.0;
                for (Int32 Ix = 0; Ix < GEOM_PHASES; Ix += 1)
                {
                    for (Int32 Iy = 0; Iy < GEOM_PHASES; Iy += 1)
                    {
                        // The phase shifts the centreline across one cell. The window stays put,
                        // and the anchor stays near the middle so the strip is not clipped.
                        Double Ox = ((GEOM_WINDOW * 0.5) + (Ix / (Double)GEOM_PHASES)) * Cell;
                        Double Oy = ((GEOM_WINDOW * 0.5) + (Iy / (Double)GEOM_PHASES)) * Cell;
                        AccumulateStraight(
                            Cell, Half, Theta, Ox, Oy, GEOM_WINDOW, GEOM_SAMPLES,
                            Swept, Flag, AreaSq, Spatial, Touch, ref Fractional);
                    }
                }

                GeomRow[] Rows = FinishRows(Swept, Flag, AreaSq, Spatial, Touch, Fractional);
                for (Int32 T = 0; T < Thresholds.Length; T += 1)
                {
                    Table.Rows[Deg, T] = Rows[T];
                }

                if ((Deg % 5) == 0)
                {
                    Console.WriteLine("geometry heading " + Deg.ToString(CultureInfo.InvariantCulture));
                }
            }

            for (Int32 T = 0; T < Thresholds.Length; T += 1)
            {
                Double SumRms = 0.0;
                Double SumRatio = 0.0;
                Double Worst = -1.0;
                Int32 WorstDeg = 0;
                for (Int32 Deg = 0; Deg <= 45; Deg += 1)
                {
                    Double Rms = Table.Rows[Deg, T].SpatialRms;
                    SumRms += Rms;
                    SumRatio += Table.Rows[Deg, T].Ratio;
                    if (Rms > Worst)
                    {
                        Worst = Rms;
                        WorstDeg = Deg;
                    }
                }

                Table.MeanRms[T] = SumRms / 46.0;
                Table.MeanRatio[T] = SumRatio / 46.0;
                Table.WorstRms[T] = Worst;
                Table.WorstHeading[T] = WorstDeg;
            }

            return Table;
        }

        /// <summary>
        /// Adds one straight-strip placement into the pooled sums.
        /// </summary>
        /// <param name="Cell">Cell side in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Theta">Strip direction, radians from east.</param>
        /// <param name="Ox">Centreline point easting.</param>
        /// <param name="Oy">Centreline point northing.</param>
        /// <param name="Window">Cells on a side.</param>
        /// <param name="Samples">Samples along one cell edge.</param>
        /// <param name="Swept">Sum of swept fractions, one slot per threshold (all equal).</param>
        /// <param name="Flag">Sum of credited fractions.</param>
        /// <param name="AreaSq">Sum of squared per-cell area misses.</param>
        /// <param name="Spatial">Sum of within-cell mean squares.</param>
        /// <param name="Touch">Touched-cell counts.</param>
        /// <param name="Fractional">Sum of fractional within-cell mean squares.</param>
        private static void AccumulateStraight
            (
            Double Cell,
            Double Half,
            Double Theta,
            Double Ox,
            Double Oy,
            Int32 Window,
            Int32 Samples,
            Double[] Swept,
            Double[] Flag,
            Double[] AreaSq,
            Double[] Spatial,
            Double[] Touch,
            ref Double Fractional
            )
        {
            Double DirX = Math.Cos(Theta);
            Double DirY = Math.Sin(Theta);
            Double Nx = -DirY;
            Double Ny = DirX;
            Double Reach = Half + (Cell * 0.7071067811865476);
            Double Step = Cell / Samples;
            Int32 Total = Samples * Samples;
            for (Int32 By = 0; By < Window; By += 1)
            {
                Double Cy = (By + 0.5) * Cell;
                for (Int32 Bx = 0; Bx < Window; Bx += 1)
                {
                    Double Cx = (Bx + 0.5) * Cell;
                    Double Signed = ((Cx - Ox) * Nx) + ((Cy - Oy) * Ny);
                    if (Signed < 0.0)
                    {
                        Signed = -Signed;
                    }

                    // The whole cell is outside the blade. Sampling it would only add zeros.
                    if (Signed >= Reach)
                    {
                        continue;
                    }

                    Int32 Hits = 0;
                    Double Y0 = By * Cell;
                    Double X0 = Bx * Cell;
                    for (Int32 Jy = 0; Jy < Samples; Jy += 1)
                    {
                        Double Y = Y0 + ((Jy + 0.5) * Step);
                        Double YPart = (Y - Oy) * Ny;
                        for (Int32 Ix = 0; Ix < Samples; Ix += 1)
                        {
                            Double X = X0 + ((Ix + 0.5) * Step);
                            Double Dist = ((X - Ox) * Nx) + YPart;
                            if (Dist < 0.0)
                            {
                                Dist = -Dist;
                            }

                            if (Dist <= Half)
                            {
                                Hits += 1;
                            }
                        }
                    }

                    if (Hits == 0)
                    {
                        continue;
                    }

                    Double F = (Double)Hits / Total;
                    Fractional += F * (1.0 - F);
                    for (Int32 T = 0; T < Thresholds.Length; T += 1)
                    {
                        Double Mark = (F >= Thresholds[T]) ? 1.0 : 0.0;
                        Double Miss = Mark - F;
                        Swept[T] += F;
                        Flag[T] += Mark;
                        AreaSq[T] += Miss * Miss;
                        // Within the cell the blade is full depth on fraction F and zero elsewhere.
                        Spatial[T] += (Mark >= 0.5) ? (1.0 - F) : F;
                        Touch[T] += 1.0;
                    }
                }
            }
        }

        /// <summary>Turns pooled sums into ratios and RMS values.</summary>
        /// <param name="Swept">Sum of swept fractions.</param>
        /// <param name="Flag">Sum of credited fractions.</param>
        /// <param name="AreaSq">Sum of squared area misses.</param>
        /// <param name="Spatial">Sum of within-cell mean squares.</param>
        /// <param name="Touch">Touched cells.</param>
        /// <param name="Fractional">Sum of fractional within-cell mean squares.</param>
        /// <returns>One row per threshold.</returns>
        private static GeomRow[] FinishRows
            (
            Double[] Swept,
            Double[] Flag,
            Double[] AreaSq,
            Double[] Spatial,
            Double[] Touch,
            Double Fractional
            )
        {
            GeomRow[] Rows = new GeomRow[Thresholds.Length];
            Double FracRms = (Touch[0] > 0.0) ? Math.Sqrt(Fractional / Touch[0]) : 0.0;
            for (Int32 T = 0; T < Thresholds.Length; T += 1)
            {
                Rows[T].Ratio = (Swept[T] > 0.0) ? (Flag[T] / Swept[T]) : 0.0;
                Rows[T].AreaRms = (Touch[T] > 0.0) ? Math.Sqrt(AreaSq[T] / Touch[T]) : 0.0;
                Rows[T].SpatialRms = (Touch[T] > 0.0) ? Math.Sqrt(Spatial[T] / Touch[T]) : 0.0;
                Rows[T].FractionalSpatial = FracRms;
                Rows[T].Touched = Touch[T];
            }

            return Rows;
        }

        /// <summary>
        /// Compares a 10° strip with the headings that square-grid symmetry says are the same strip.
        /// </summary>
        /// <param name="Cell">Cell side in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Text">Report being built.</param>
        /// <returns>True when the 30% area ratios agree.</returns>
        private static Boolean SymmetryCheck
            (
            Double Cell,
            Double Half,
            StringBuilder Text
            )
        {
            // 80° is 10° from north. 100° folds to the same. 190° is 10° reversed.
            Double[] Degrees = { 10.0, 80.0, 100.0, 190.0 };
            Double[] Ratios = new Double[Degrees.Length];
            for (Int32 Index = 0; Index < Degrees.Length; Index += 1)
            {
                Double[] Swept = new Double[Thresholds.Length];
                Double[] Flag = new Double[Thresholds.Length];
                Double[] AreaSq = new Double[Thresholds.Length];
                Double[] Spatial = new Double[Thresholds.Length];
                Double[] Touch = new Double[Thresholds.Length];
                Double Fractional = 0.0;
                Double Theta = Degrees[Index] * Math.PI / 180.0;
                for (Int32 Ix = 0; Ix < GEOM_PHASES; Ix += 1)
                {
                    for (Int32 Iy = 0; Iy < GEOM_PHASES; Iy += 1)
                    {
                        Double Ox = ((GEOM_WINDOW * 0.5) + (Ix / (Double)GEOM_PHASES)) * Cell;
                        Double Oy = ((GEOM_WINDOW * 0.5) + (Iy / (Double)GEOM_PHASES)) * Cell;
                        AccumulateStraight(
                            Cell, Half, Theta, Ox, Oy, GEOM_WINDOW, GEOM_SAMPLES,
                            Swept, Flag, AreaSq, Spatial, Touch, ref Fractional);
                    }
                }

                Ratios[Index] = (Swept[4] > 0.0) ? (Flag[4] / Swept[4]) : 0.0;
            }

            Text.AppendLine(String.Format(
                CultureInfo.InvariantCulture,
                "symmetry_30pct ratio_at_10={0:0.000} at_80={1:0.000} at_100={2:0.000} at_190={3:0.000}",
                Ratios[0],
                Ratios[1],
                Ratios[2],
                Ratios[3]));
            Boolean Ok = true;
            for (Int32 Index = 1; Index < Ratios.Length; Index += 1)
            {
                if (Math.Abs(Ratios[Index] - Ratios[0]) > 0.03)
                {
                    Ok = false;
                }
            }

            Text.AppendLine(Ok ? "symmetry_check=pass" : "symmetry_check=FAIL");
            return Ok;
        }

        /// <summary>Writes the straight-strip table and the per-degree choice.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Table">Straight-strip results.</param>
        /// <param name="BestPath">Where the per-degree threshold is written.</param>
        private static void WriteStraight
            (
            StringBuilder Text,
            GeomTable Table
            )
        {
            Text.AppendLine();
            Text.AppendLine("straight strips. ratio = credited cell area / swept area. spatial_rms is the within-cell miss (0 = the cells match the blade, 1 = a whole cell wrong). area_rms is the RMS of (flag − fraction).");
            Text.AppendLine("heading threshold ratio spatial_rms area_rms fractional_spatial");
            for (Int32 Deg = 0; Deg <= 45; Deg += 5)
            {
                for (Int32 T = 0; T < Thresholds.Length; T += 1)
                {
                    GeomRow Row = Table.Rows[Deg, T];
                    Text.AppendLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0,3} {1,6:0} {2,8:0.000} {3,8:0.000} {4,8:0.000} {5,8:0.000}",
                        Deg,
                        Thresholds[T] * 100.0,
                        Row.Ratio,
                        Row.SpatialRms,
                        Row.AreaRms,
                        Row.FractionalSpatial));
                }
            }

            Text.AppendLine();
            Text.AppendLine("threshold mean_spatial worst_spatial worst_heading mean_ratio");
            for (Int32 T = 0; T < Thresholds.Length; T += 1)
            {
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0,6:0} {1,8:0.000} {2,8:0.000} {3,4} {4,8:0.000}",
                    Thresholds[T] * 100.0,
                    Table.MeanRms[T],
                    Table.WorstRms[T],
                    Table.WorstHeading[T],
                    Table.MeanRatio[T]));
            }
        }

        /// <summary>Picks, for each degree, the threshold with the lowest within-cell miss, and writes it.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Table">Straight-strip results.</param>
        /// <param name="BestPath">Destination of the machine-readable list.</param>
        private static void WriteBest
            (
            StringBuilder Text,
            GeomTable Table,
            String BestPath
            )
        {
            StringBuilder Best = new StringBuilder();
            Best.AppendLine("# deg threshold spatial_rms ratio");
            Text.AppendLine();
            Text.AppendLine("per-degree choice (lowest spatial_rms, then ratio closest to 1)");
            for (Int32 Deg = 0; Deg <= 45; Deg += 1)
            {
                Int32 Pick = 0;
                for (Int32 T = 1; T < Thresholds.Length; T += 1)
                {
                    GeomRow Have = Table.Rows[Deg, Pick];
                    GeomRow Next = Table.Rows[Deg, T];
                    Double HaveBias = Math.Abs(Have.Ratio - 1.0);
                    Double NextBias = Math.Abs(Next.Ratio - 1.0);
                    if ((Next.SpatialRms < Have.SpatialRms - 1e-9)
                        || ((Math.Abs(Next.SpatialRms - Have.SpatialRms) <= 1e-9) && (NextBias < HaveBias)))
                    {
                        Pick = T;
                    }
                }

                Best.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1:0.00} {2:0.0000} {3:0.0000}",
                    Deg,
                    Thresholds[Pick],
                    Table.Rows[Deg, Pick].SpatialRms,
                    Table.Rows[Deg, Pick].Ratio));
                if ((Deg % 5) == 0)
                {
                    Text.AppendLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "deg {0} -> {1:0}% spatial {2:0.000} ratio {3:0.000}",
                        Deg,
                        Thresholds[Pick] * 100.0,
                        Table.Rows[Deg, Pick].SpatialRms,
                        Table.Rows[Deg, Pick].Ratio));
                }
            }

            WriteText(BestPath, Best.ToString());
        }

        /// <summary>Index of the lowest spatial RMS, breaking ties toward a ratio of 1.</summary>
        /// <param name="Rows">One row per threshold.</param>
        /// <returns>The index.</returns>
        private static Int32 BestIndex
            (
            GeomRow[] Rows
            )
        {
            Int32 Pick = 0;
            for (Int32 T = 1; T < Rows.Length; T += 1)
            {
                Double HaveBias = Math.Abs(Rows[Pick].Ratio - 1.0);
                Double NextBias = Math.Abs(Rows[T].Ratio - 1.0);
                if ((Rows[T].SpatialRms < Rows[Pick].SpatialRms - 1e-9)
                    || ((Math.Abs(Rows[T].SpatialRms - Rows[Pick].SpatialRms) <= 1e-9) && (NextBias < HaveBias)))
                {
                    Pick = T;
                }
            }

            return Pick;
        }

        /// <summary>
        /// Averages circular arcs of one radius over midpoint headings and one-cell shifts.
        /// </summary>
        /// <param name="Cell">Cell side in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Radius">Centreline radius in metres.</param>
        /// <returns>One row per threshold.</returns>
        private static GeomRow[] ModelArc
            (
            Double Cell,
            Double Half,
            Double Radius
            )
        {
            Double[] Swept = new Double[Thresholds.Length];
            Double[] Flag = new Double[Thresholds.Length];
            Double[] AreaSq = new Double[Thresholds.Length];
            Double[] Spatial = new Double[Thresholds.Length];
            Double[] Touch = new Double[Thresholds.Length];
            Double Fractional = 0.0;
            // A long tight arc would loop over itself and count the same ground twice.
            Double Sweep = Math.Min(Math.PI / 3.0, (12.0 * Cell) / Radius);
            Int32 Window = GEOM_WINDOW + (Int32)Math.Ceiling((Radius * Sweep) / Cell) + 4;
            if (Window > 80)
            {
                Window = 80;
            }

            Double MidX = Window * Cell * 0.5;
            Double MidY = MidX;
            for (Int32 Deg = 0; Deg <= 45; Deg += 15)
            {
                Double Mid = Deg * Math.PI / 180.0;
                Double A0 = Mid - (Sweep * 0.5);
                for (Int32 Ix = 0; Ix < 8; Ix += 1)
                {
                    for (Int32 Iy = 0; Iy < 8; Iy += 1)
                    {
                        Double ShiftX = ((Ix / 8.0) - 0.5) * Cell;
                        Double ShiftY = ((Iy / 8.0) - 0.5) * Cell;
                        // The arc midpoint sits on the window centre, then slides by one cell.
                        Double Cx = MidX - (Radius * Math.Cos(Mid)) + ShiftX;
                        Double Cy = MidY - (Radius * Math.Sin(Mid)) + ShiftY;
                        AccumulateArc(
                            Cell, Half, Cx, Cy, Radius, A0, Sweep, Window, GEOM_SAMPLES,
                            Swept, Flag, AreaSq, Spatial, Touch, ref Fractional);
                    }
                }
            }

            Console.WriteLine("geometry radius " + Radius.ToString("0.00", CultureInfo.InvariantCulture));
            return FinishRows(Swept, Flag, AreaSq, Spatial, Touch, Fractional);
        }

        /// <summary>Adds one arc placement into the pooled sums.</summary>
        /// <param name="Cell">Cell side in metres.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Cx">Arc centre easting.</param>
        /// <param name="Cy">Arc centre northing.</param>
        /// <param name="Radius">Centreline radius in metres.</param>
        /// <param name="A0">Start angle, radians from east.</param>
        /// <param name="Sweep">Turn in radians, counter-clockwise from <paramref name="A0"/>.</param>
        /// <param name="Window">Cells on a side.</param>
        /// <param name="Samples">Samples along one cell edge.</param>
        /// <param name="Swept">Sum of swept fractions.</param>
        /// <param name="Flag">Sum of credited fractions.</param>
        /// <param name="AreaSq">Sum of squared area misses.</param>
        /// <param name="Spatial">Sum of within-cell mean squares.</param>
        /// <param name="Touch">Touched-cell counts.</param>
        /// <param name="Fractional">Sum of fractional within-cell mean squares.</param>
        private static void AccumulateArc
            (
            Double Cell,
            Double Half,
            Double Cx,
            Double Cy,
            Double Radius,
            Double A0,
            Double Sweep,
            Int32 Window,
            Int32 Samples,
            Double[] Swept,
            Double[] Flag,
            Double[] AreaSq,
            Double[] Spatial,
            Double[] Touch,
            ref Double Fractional
            )
        {
            Double Step = Cell / Samples;
            Int32 Total = Samples * Samples;
            Double Inner = Radius - Half;
            Double Outer = Radius + Half;
            if (Inner < 0.0)
            {
                Inner = 0.0;
            }

            for (Int32 By = 0; By < Window; By += 1)
            {
                Double YCell = By * Cell;
                for (Int32 Bx = 0; Bx < Window; Bx += 1)
                {
                    Double XCell = Bx * Cell;
                    Double CenterX = XCell + (Cell * 0.5);
                    Double CenterY = YCell + (Cell * 0.5);
                    Double Vx = CenterX - Cx;
                    Double Vy = CenterY - Cy;
                    Double CenterR = Math.Sqrt((Vx * Vx) + (Vy * Vy));
                    // A cell farther than this from the ring cannot meet the blade.
                    if ((CenterR > (Outer + (Cell * 0.75))) || (CenterR < (Inner - (Cell * 0.75))))
                    {
                        continue;
                    }

                    Int32 Hits = 0;
                    for (Int32 Jy = 0; Jy < Samples; Jy += 1)
                    {
                        Double Y = YCell + ((Jy + 0.5) * Step);
                        for (Int32 Ix = 0; Ix < Samples; Ix += 1)
                        {
                            Double X = XCell + ((Ix + 0.5) * Step);
                            Double Dx = X - Cx;
                            Double Dy = Y - Cy;
                            Double R = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                            if ((R < Inner) || (R > Outer))
                            {
                                continue;
                            }

                            Double Ang = Math.Atan2(Dy, Dx) - A0;
                            while (Ang > Math.PI)
                            {
                                Ang -= 2.0 * Math.PI;
                            }

                            while (Ang < -Math.PI)
                            {
                                Ang += 2.0 * Math.PI;
                            }

                            if ((Ang >= 0.0) && (Ang <= Sweep))
                            {
                                Hits += 1;
                            }
                        }
                    }

                    if (Hits == 0)
                    {
                        continue;
                    }

                    Double F = (Double)Hits / Total;
                    Fractional += F * (1.0 - F);
                    for (Int32 T = 0; T < Thresholds.Length; T += 1)
                    {
                        Double Mark = (F >= Thresholds[T]) ? 1.0 : 0.0;
                        Double Miss = Mark - F;
                        Swept[T] += F;
                        Flag[T] += Mark;
                        AreaSq[T] += Miss * Miss;
                        Spatial[T] += (Mark >= 0.5) ? (1.0 - F) : F;
                        Touch[T] += 1.0;
                    }
                }
            }
        }

        /// <summary>Reads the per-degree threshold list.</summary>
        /// <param name="Path">File written by <see cref="WriteBest"/>.</param>
        /// <returns>46 thresholds, index = degrees.</returns>
        private static Double[] ReadBest
            (
            String Path
            )
        {
            Double[] Best = new Double[46];
            for (Int32 Deg = 0; Deg < Best.Length; Deg += 1)
            {
                Best[Deg] = 0.50;
            }

            foreach (String Line in File.ReadAllLines(Path))
            {
                if ((Line.Length == 0) || Line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }

                String[] Parts = Line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (Parts.Length < 2)
                {
                    continue;
                }

                Int32 Deg = Int32.Parse(Parts[0], CultureInfo.InvariantCulture);
                Double Value = Double.Parse(Parts[1], CultureInfo.InvariantCulture);
                if ((Deg >= 0) && (Deg <= 45))
                {
                    Best[Deg] = Value;
                }
            }

            return Best;
        }

        /// <summary>Groups guidance into blade-down lanes and records heading and curvature.</summary>
        /// <param name="Result">Finished plan.</param>
        /// <param name="Grid">Field grid. Unused except to keep the signature next to the other builders.</param>
        /// <returns>The lanes.</returns>
        private static List<Lane> BuildLanes
            (
            HaulBuilderResult Result,
            Grid Grid
            )
        {
            List<Lane> Lanes = new List<Lane>();
            List<GuidancePoint>? Points = Result.GuidancePoints;
            if ((Points == null) || (Points.Count == 0))
            {
                return Lanes;
            }

            List<(Double X, Double Y)> Run = new List<(Double X, Double Y)>();
            Int32 RunPass = -1;
            String RunAction = String.Empty;
            for (Int32 Index = 0; Index <= Points.Count; Index += 1)
            {
                Boolean Down = false;
                GuidancePoint? Point = null;
                if (Index < Points.Count)
                {
                    Point = Points[Index];
                    Down = String.Equals(Point.Blade, "DOWN", StringComparison.Ordinal)
                        && (String.Equals(Point.Action, "CUT", StringComparison.Ordinal)
                            || String.Equals(Point.Action, "FILL", StringComparison.Ordinal)
                            || String.Equals(Point.Action, "GRADE", StringComparison.Ordinal));
                }

                Boolean Continue = false;
                if (Down && (Point != null) && (Run.Count > 0))
                {
                    (Double X, Double Y) Last = Run[Run.Count - 1];
                    Double Dx = Point.X - Last.X;
                    Double Dy = Point.Y - Last.Y;
                    Double Step = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                    Continue = (Point.PassNo - 1 == RunPass)
                        && String.Equals(Point.Action, RunAction, StringComparison.Ordinal)
                        && (Step < LANE_GAP_M);
                }

                if (!Continue && (Run.Count >= 2))
                {
                    Lanes.Add(MakeLane(Run, RunPass, RunAction));
                }

                if (!Continue)
                {
                    Run = new List<(Double X, Double Y)>();
                }

                if (Down && (Point != null))
                {
                    if (Run.Count == 0)
                    {
                        RunPass = Point.PassNo - 1;
                        RunAction = Point.Action;
                    }

                    (Double X, Double Y) Here = (Point.X, Point.Y);
                    if ((Run.Count == 0) || (Distance(Run[Run.Count - 1], Here) > 0.001))
                    {
                        Run.Add(Here);
                    }
                }
            }

            // Grid is part of the call so a later change can mask lanes. The polyline is already in world metres.
            _ = Grid.Width;
            return Lanes;
        }

        /// <summary>Builds one lane and its heading and curvature bins.</summary>
        /// <param name="Run">Centreline points.</param>
        /// <param name="PassIndex">Zero-based pass.</param>
        /// <param name="Action">CUT, FILL, or GRADE.</param>
        /// <returns>The lane.</returns>
        private static Lane MakeLane
            (
            List<(Double X, Double Y)> Run,
            Int32 PassIndex,
            String Action
            )
        {
            Lane Lane = new Lane
            {
                PassIndex = PassIndex,
                Cut = String.Equals(Action, "CUT", StringComparison.Ordinal),
                Grade = String.Equals(Action, "GRADE", StringComparison.Ordinal),
                X = new Double[Run.Count],
                Y = new Double[Run.Count],
            };
            for (Int32 Index = 0; Index < Run.Count; Index += 1)
            {
                Lane.X[Index] = Run[Index].X;
                Lane.Y[Index] = Run[Index].Y;
            }

            for (Int32 Index = 1; Index < Run.Count; Index += 1)
            {
                Double Dx = Lane.X[Index] - Lane.X[Index - 1];
                Double Dy = Lane.Y[Index] - Lane.Y[Index - 1];
                Double Length = Math.Sqrt((Dx * Dx) + (Dy * Dy));
                if (Length <= 0.0)
                {
                    continue;
                }

                Lane.LengthM += Length;
                Int32 Bin = HeadingBin(FoldDegrees(Math.Atan2(Dy, Dx)));
                Lane.HeadingBins[Bin] += Length;
            }

            // Curvature over a 2 m base, so a single half-metre wiggle is not read as a tight turn.
            AddCurvature(Lane);
            return Lane;
        }

        /// <summary>Fills the lane's curvature bins from heading change over about two metres.</summary>
        /// <param name="Lane">Lane being measured.</param>
        private static void AddCurvature
            (
            Lane Lane
            )
        {
            Double[] Along = new Double[Lane.X.Length];
            for (Int32 Index = 1; Index < Lane.X.Length; Index += 1)
            {
                Double Dx = Lane.X[Index] - Lane.X[Index - 1];
                Double Dy = Lane.Y[Index] - Lane.Y[Index - 1];
                Along[Index] = Along[Index - 1] + Math.Sqrt((Dx * Dx) + (Dy * Dy));
            }

            const Double Base = 2.0;
            Int32 Ahead = 0;
            Int32 Behind = 0;
            for (Int32 Index = 1; Index < Lane.X.Length; Index += 1)
            {
                Double Here = Along[Index];
                if (Here < Base)
                {
                    continue;
                }

                while ((Ahead < Lane.X.Length - 1) && (Along[Ahead] < (Here + Base)))
                {
                    Ahead += 1;
                }

                while ((Behind < Index) && (Along[Behind] < (Here - Base)))
                {
                    Behind += 1;
                }

                if ((Along[Ahead] - Here) < (Base * 0.5))
                {
                    continue;
                }

                Double InX = Lane.X[Index] - Lane.X[Behind];
                Double InY = Lane.Y[Index] - Lane.Y[Behind];
                Double OutX = Lane.X[Ahead] - Lane.X[Index];
                Double OutY = Lane.Y[Ahead] - Lane.Y[Index];
                Double InLen = Math.Sqrt((InX * InX) + (InY * InY));
                Double OutLen = Math.Sqrt((OutX * OutX) + (OutY * OutY));
                if ((InLen < 0.2) || (OutLen < 0.2))
                {
                    continue;
                }

                Double Cross = (InX * OutY) - (InY * OutX);
                Double Dot = (InX * OutX) + (InY * OutY);
                Double Turn = Math.Abs(Math.Atan2(Cross, Dot));
                Double Piece = Along[Index] - Along[Index - 1];
                Int32 Bin = 5;
                if (Turn > 1e-4)
                {
                    Double Radius = ((InLen + OutLen) * 0.5) / Turn;
                    if (Radius < 8.0)
                    {
                        Bin = 0;
                    }
                    else if (Radius < 15.0)
                    {
                        Bin = 1;
                    }
                    else if (Radius < 30.0)
                    {
                        Bin = 2;
                    }
                    else if (Radius < 60.0)
                    {
                        Bin = 3;
                    }
                    else if (Radius < 120.0)
                    {
                        Bin = 4;
                    }
                }

                Lane.CurveBins[Bin] += Piece;
            }
        }

        /// <summary>Recorded cut and fill depths, keyed by pass and cell.</summary>
        /// <param name="Result">Finished plan.</param>
        /// <returns>The depths in metres.</returns>
        private static Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> CreditDepths
            (
            HaulBuilderResult Result
            )
        {
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> Credit =
                new Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double>();
            IReadOnlyList<Pass>? Passes = Result.Route?.OrderedPasses;
            if (Passes == null)
            {
                return Credit;
            }

            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass Pass = Passes[Index];
                AddCredit(Credit, Index, Pass.CutCells, true);
                AddCredit(Credit, Index, Pass.FillCells, false);
            }

            return Credit;
        }

        /// <summary>Adds one side of a pass into the credit map. A repeated cell keeps the later depth.</summary>
        /// <param name="Credit">Map being filled.</param>
        /// <param name="PassIndex">Zero-based pass.</param>
        /// <param name="Cells">Cells and depths. Null is ignored.</param>
        /// <param name="Cut">True for cut.</param>
        private static void AddCredit
            (
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> Credit,
            Int32 PassIndex,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells,
            Boolean Cut
            )
        {
            if (Cells == null)
            {
                return;
            }

            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                Credit[(PassIndex, Entry.Cell.Bx, Entry.Cell.By, Cut)] = Entry.DepthM;
            }
        }

        /// <summary>
        /// Gives each credited cell to the nearest lane of that pass and stores the lane mean depth.
        /// </summary>
        /// <param name="Lanes">Lanes being updated.</param>
        /// <param name="Grid">Cell centres.</param>
        /// <param name="Credit">Recorded depths.</param>
        /// <param name="Owner">Receives the lane index for each credited cell.</param>
        private static void AssignOwners
            (
            List<Lane> Lanes,
            Grid Grid,
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> Credit,
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Int32> Owner
            )
        {
            Int32[] Counts = new Int32[Lanes.Count];
            Double[] Sums = new Double[Lanes.Count];
            // A pass has a few lanes. Searching every lane on the field for every cell is the slow path.
            Dictionary<(Int32 Pass, Boolean Cut), List<Int32>> ByPass =
                new Dictionary<(Int32 Pass, Boolean Cut), List<Int32>>();
            for (Int32 Index = 0; Index < Lanes.Count; Index += 1)
            {
                Lane Lane = Lanes[Index];
                if (Lane.Grade)
                {
                    continue;
                }

                (Int32 Pass, Boolean Cut) Key = (Lane.PassIndex, Lane.Cut);
                if (!ByPass.TryGetValue(Key, out List<Int32>? List))
                {
                    List = new List<Int32>();
                    ByPass[Key] = List;
                }

                List.Add(Index);
            }

            foreach (KeyValuePair<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> Entry in Credit)
            {
                Double Cx = Grid.MinX + ((Entry.Key.Bx + 0.5) * Grid.GridSizeM);
                Double Cy = Grid.MinY + ((Entry.Key.By + 0.5) * Grid.GridSizeM);
                Int32 Best = -1;
                Double BestDist = Double.MaxValue;
                if (ByPass.TryGetValue((Entry.Key.Pass, Entry.Key.Cut), out List<Int32>? Candidates))
                {
                    for (Int32 Look = 0; Look < Candidates.Count; Look += 1)
                    {
                        Int32 Index = Candidates[Look];
                        Double Dist = ClampedDistance(Lanes[Index], Cx, Cy);
                        if (Dist < BestDist)
                        {
                            BestDist = Dist;
                            Best = Index;
                        }
                    }
                }

                if (Best < 0)
                {
                    continue;
                }

                Owner[Entry.Key] = Best;
                Counts[Best] += 1;
                Sums[Best] += Entry.Value;
            }

            for (Int32 Index = 0; Index < Lanes.Count; Index += 1)
            {
                if (Counts[Index] > 0)
                {
                    Lanes[Index].MeanDepthM = Sums[Index] / Counts[Index];
                }
            }
        }

        /// <summary>
        /// Samples every cell the lane can reach. A credited cell is kept even when the blade misses it.
        /// </summary>
        /// <param name="Lanes">Published lanes.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Credit">Recorded depths.</param>
        /// <param name="Owner">Lane that owns each credited cell.</param>
        /// <returns>Hits indexed by cell, row-major.</returns>
        private static List<Hit>[] RasterHits
            (
            List<Lane> Lanes,
            Grid Grid,
            Double Half,
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Double> Credit,
            Dictionary<(Int32 Pass, Int32 Bx, Int32 By, Boolean Cut), Int32> Owner
            )
        {
            List<Hit>[] Cells = new List<Hit>[Grid.Width * Grid.Height];
            Double Reach = Half + (Grid.GridSizeM * 0.7071067811865476);
            for (Int32 LaneIndex = 0; LaneIndex < Lanes.Count; LaneIndex += 1)
            {
                Lane Lane = Lanes[LaneIndex];
                if (Lane.Grade || (Lane.X.Length < 2))
                {
                    continue;
                }

                Int32 X0 = Grid.Width;
                Int32 X1 = 0;
                Int32 Y0 = Grid.Height;
                Int32 Y1 = 0;
                for (Int32 Point = 0; Point < Lane.X.Length; Point += 1)
                {
                    Int32 Bx = (Int32)Math.Floor((Lane.X[Point] - Grid.MinX) / Grid.GridSizeM);
                    Int32 By = (Int32)Math.Floor((Lane.Y[Point] - Grid.MinY) / Grid.GridSizeM);
                    if (Bx < X0) X0 = Bx;
                    if (Bx > X1) X1 = Bx;
                    if (By < Y0) Y0 = By;
                    if (By > Y1) Y1 = By;
                }

                Int32 Pad = (Int32)Math.Ceiling((Half / Grid.GridSizeM) + 1.5);
                X0 = Math.Max(0, X0 - Pad);
                Y0 = Math.Max(0, Y0 - Pad);
                X1 = Math.Min(Grid.Width - 1, X1 + Pad);
                Y1 = Math.Min(Grid.Height - 1, Y1 + Pad);
                for (Int32 By = Y0; By <= Y1; By += 1)
                {
                    for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                    {
                        if (!Grid.Valid[By, Bx])
                        {
                            continue;
                        }

                        Double Cx = Grid.MinX + ((Bx + 0.5) * Grid.GridSizeM);
                        Double Cy = Grid.MinY + ((By + 0.5) * Grid.GridSizeM);
                        (Double Dist, Double Heading) Near = Nearest(Lane, Cx, Cy);
                        (Int32 Pass, Int32 Bx, Int32 By, Boolean Cut) Key = (Lane.PassIndex, Bx, By, Lane.Cut);
                        Boolean IsOwner = Owner.TryGetValue(Key, out Int32 Owned) && (Owned == LaneIndex);
                        if ((Near.Dist >= Reach) && !IsOwner)
                        {
                            continue;
                        }

                        Double Fraction = CellFraction(Lane, Grid, Bx, By, Half);
                        if ((Fraction <= 0.0) && !IsOwner)
                        {
                            continue;
                        }

                        Double Depth = 0.0;
                        Boolean Credited = false;
                        if (IsOwner && Credit.TryGetValue(Key, out Double Recorded))
                        {
                            Depth = Recorded;
                            Credited = true;
                        }
                        else if (!Credit.ContainsKey(Key))
                        {
                            // The blade still crosses the cell. The pass depth is the mean of the cells it did list.
                            Depth = Lane.MeanDepthM;
                        }
                        else
                        {
                            // Another lane of this pass already owns the recorded depth. Do not count it twice.
                            continue;
                        }

                        Hit Hit = new Hit
                        {
                            Lane = LaneIndex,
                            Bx = Bx,
                            By = By,
                            Fraction = Fraction,
                            DepthM = Depth,
                            Cut = Lane.Cut,
                            Credited = Credited,
                            HeadingDeg = Near.Heading,
                        };
                        Int32 Slot = (By * Grid.Width) + Bx;
                        List<Hit>? List = Cells[Slot];
                        if (List == null)
                        {
                            List = new List<Hit>(2);
                            Cells[Slot] = List;
                        }

                        List.Add(Hit);
                    }
                }

                if (((LaneIndex % 400) == 0) && (LaneIndex > 0))
                {
                    Console.WriteLine("raster lane " + LaneIndex.ToString(CultureInfo.InvariantCulture));
                }
            }

            return Cells;
        }

        /// <summary>
        /// Compares a 32-sample fraction with a 96-sample fraction on a handful of partial cells.
        /// </summary>
        /// <param name="Lanes">Lanes the hits came from.</param>
        /// <param name="Grid">Field grid.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Hits">Raster hits.</param>
        /// <returns>Mean absolute difference. Zero when no partial cell was found.</returns>
        private static Double RasterCheck
            (
            List<Lane> Lanes,
            Grid Grid,
            Double Half,
            List<Hit>[] Hits
            )
        {
            Double Sum = 0.0;
            Int32 Count = 0;
            for (Int32 Slot = 0; (Slot < Hits.Length) && (Count < 40); Slot += 1)
            {
                List<Hit>? List = Hits[Slot];
                if (List == null)
                {
                    continue;
                }

                for (Int32 Index = 0; (Index < List.Count) && (Count < 40); Index += 1)
                {
                    Hit Hit = List[Index];
                    if ((Hit.Fraction < 0.05) || (Hit.Fraction > 0.95))
                    {
                        continue;
                    }

                    Double Fine = CellFraction(Lanes[Hit.Lane], Grid, Hit.Bx, Hit.By, Half, 96);
                    Sum += Math.Abs(Fine - Hit.Fraction);
                    Count += 1;
                }
            }

            return (Count > 0) ? (Sum / Count) : 0.0;
        }

        /// <summary>Swept fraction of one cell. Samples sit at the centres of a uniform grid.</summary>
        /// <param name="Lane">Centreline.</param>
        /// <param name="Grid">Cell square.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="Samples">Samples along one edge. The default is the field sample count.</param>
        /// <returns>Fraction from 0 to 1.</returns>
        private static Double CellFraction
            (
            Lane Lane,
            Grid Grid,
            Int32 Bx,
            Int32 By,
            Double Half,
            Int32 Samples = CELL_SAMPLES
            )
        {
            Double Step = Grid.GridSizeM / Samples;
            Double X0 = Grid.MinX + (Bx * Grid.GridSizeM);
            Double Y0 = Grid.MinY + (By * Grid.GridSizeM);
            // A convex blade that covers every corner covers the square. Empty corners still get sampled.
            if (Covered(Lane, X0, Y0, Half)
                && Covered(Lane, X0 + Grid.GridSizeM, Y0, Half)
                && Covered(Lane, X0, Y0 + Grid.GridSizeM, Half)
                && Covered(Lane, X0 + Grid.GridSizeM, Y0 + Grid.GridSizeM, Half))
            {
                return 1.0;
            }

            Int32 Hits = 0;
            Int32 Total = Samples * Samples;
            for (Int32 Jy = 0; Jy < Samples; Jy += 1)
            {
                Double Y = Y0 + ((Jy + 0.5) * Step);
                for (Int32 Ix = 0; Ix < Samples; Ix += 1)
                {
                    Double X = X0 + ((Ix + 0.5) * Step);
                    if (Covered(Lane, X, Y, Half))
                    {
                        Hits += 1;
                    }
                }
            }

            return (Double)Hits / Total;
        }

        /// <summary>
        /// True when the point lies within the blade of some segment, and not past either end.
        /// A projection that falls beyond a segment is the round cap a straight blade does not cut.
        /// </summary>
        /// <param name="Lane">Centreline.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <returns>True when the blade covers the point.</returns>
        private static Boolean Covered
            (
            Lane Lane,
            Double X,
            Double Y,
            Double Half
            )
        {
            Double HalfSq = Half * Half;
            for (Int32 Index = 1; Index < Lane.X.Length; Index += 1)
            {
                Double Ax = Lane.X[Index - 1];
                Double Ay = Lane.Y[Index - 1];
                Double Bx = Lane.X[Index];
                Double By = Lane.Y[Index];
                Double LoX = (Ax < Bx ? Ax : Bx) - Half;
                Double HiX = (Ax > Bx ? Ax : Bx) + Half;
                Double LoY = (Ay < By ? Ay : By) - Half;
                Double HiY = (Ay > By ? Ay : By) + Half;
                if ((X < LoX) || (X > HiX) || (Y < LoY) || (Y > HiY))
                {
                    continue;
                }

                Double Dx = Bx - Ax;
                Double Dy = By - Ay;
                Double LenSq = (Dx * Dx) + (Dy * Dy);
                if (LenSq <= 1e-12)
                {
                    continue;
                }

                Double T = (((X - Ax) * Dx) + ((Y - Ay) * Dy)) / LenSq;
                if ((T < 0.0) || (T > 1.0))
                {
                    continue;
                }

                Double Ex = X - (Ax + (T * Dx));
                Double Ey = Y - (Ay + (T * Dy));
                if (((Ex * Ex) + (Ey * Ey)) <= HalfSq)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Distance from a point to the polyline, using the round cap so a near miss is not dropped.</summary>
        /// <param name="Lane">Centreline.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <returns>Metres.</returns>
        private static Double ClampedDistance
            (
            Lane Lane,
            Double X,
            Double Y
            )
        {
            Double Best = Double.MaxValue;
            for (Int32 Index = 1; Index < Lane.X.Length; Index += 1)
            {
                Double Ax = Lane.X[Index - 1];
                Double Ay = Lane.Y[Index - 1];
                Double Bx = Lane.X[Index];
                Double By = Lane.Y[Index];
                Double Dx = Bx - Ax;
                Double Dy = By - Ay;
                Double LenSq = (Dx * Dx) + (Dy * Dy);
                Double T = 0.0;
                if (LenSq > 1e-12)
                {
                    T = (((X - Ax) * Dx) + ((Y - Ay) * Dy)) / LenSq;
                    if (T < 0.0) T = 0.0;
                    if (T > 1.0) T = 1.0;
                }

                Double Ex = X - (Ax + (T * Dx));
                Double Ey = Y - (Ay + (T * Dy));
                Double Dist = Math.Sqrt((Ex * Ex) + (Ey * Ey));
                if (Dist < Best)
                {
                    Best = Dist;
                }
            }

            return Best;
        }

        /// <summary>
        /// Nearest point whose projection lands on a segment, and that segment's folded heading.
        /// </summary>
        /// <param name="Lane">Centreline.</param>
        /// <param name="X">Easting.</param>
        /// <param name="Y">Northing.</param>
        /// <returns>Distance in metres and heading folded into 0–45°.</returns>
        private static (Double Dist, Double Heading) Nearest
            (
            Lane Lane,
            Double X,
            Double Y
            )
        {
            Double Best = Double.MaxValue;
            Double Heading = 0.0;
            Boolean Found = false;
            for (Int32 Index = 1; Index < Lane.X.Length; Index += 1)
            {
                Double Ax = Lane.X[Index - 1];
                Double Ay = Lane.Y[Index - 1];
                Double Bx = Lane.X[Index];
                Double By = Lane.Y[Index];
                Double Dx = Bx - Ax;
                Double Dy = By - Ay;
                Double LenSq = (Dx * Dx) + (Dy * Dy);
                if (LenSq <= 1e-12)
                {
                    continue;
                }

                Double T = (((X - Ax) * Dx) + ((Y - Ay) * Dy)) / LenSq;
                if (T < 0.0) T = 0.0;
                if (T > 1.0) T = 1.0;
                Double Ex = X - (Ax + (T * Dx));
                Double Ey = Y - (Ay + (T * Dy));
                Double Dist = Math.Sqrt((Ex * Ex) + (Ey * Ey));
                if (Dist < Best)
                {
                    Best = Dist;
                    Heading = FoldDegrees(Math.Atan2(Dy, Dx));
                    Found = true;
                }
            }

            return Found ? (Best, Heading) : (Double.MaxValue, 0.0);
        }

        /// <summary>Writes hauls, hours, and diesel. They are the same at every threshold because the plan was not rebuilt.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Result">Finished plan.</param>
        private static void WriteSide
            (
            StringBuilder Text,
            HaulBuilderResult Result
            )
        {
            Int32 Hauls = Result.Route?.OrderedPasses?.Count ?? 0;
            Text.AppendLine("side hauls=" + Hauls.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("side deterministic_hours=" + (Result.Metrics?.DeterministicHours ?? 0.0).ToString("0.000", CultureInfo.InvariantCulture));
            Text.AppendLine("side scheduled_hours=" + (Result.Metrics?.ScheduledHours ?? 0.0).ToString("0.000", CultureInfo.InvariantCulture));
            Double Gallons = Result.DieselEstimate?.TotalGallons ?? 0.0;
            Text.AppendLine("side diesel_gal=" + Gallons.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("side cut_bcy=" + (Result.EndSurface?.CutBcy ?? 0.0).ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("side dumped_bcy=" + (Result.EndSurface?.DumpedBcy ?? 0.0).ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("side fingerprint=" + (Result.PlanFingerprint ?? String.Empty));
        }

        /// <summary>Writes blade-down length by heading bin and by curvature bin.</summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Lanes">Published lanes, including grade.</param>
        private static void WriteLaneMix
            (
            StringBuilder Text,
            List<Lane> Lanes
            )
        {
            Double[] Heading = new Double[9];
            Double[] Curve = new Double[6];
            Double Cut = 0.0;
            Double Fill = 0.0;
            Double Grade = 0.0;
            Int32 Count = 0;
            foreach (Lane Lane in Lanes)
            {
                Count += 1;
                if (Lane.Grade)
                {
                    Grade += Lane.LengthM;
                }
                else if (Lane.Cut)
                {
                    Cut += Lane.LengthM;
                }
                else
                {
                    Fill += Lane.LengthM;
                }

                for (Int32 Bin = 0; Bin < 9; Bin += 1)
                {
                    Heading[Bin] += Lane.HeadingBins[Bin];
                }

                for (Int32 Bin = 0; Bin < 6; Bin += 1)
                {
                    Curve[Bin] += Lane.CurveBins[Bin];
                }
            }

            Text.AppendLine("lanes=" + Count.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("length_cut_m=" + Cut.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("length_fill_m=" + Fill.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("length_grade_m=" + Grade.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("heading_bins_m 0-5 5-10 10-15 15-20 20-25 25-30 30-35 35-40 40-45");
            Text.Append("heading_m");
            for (Int32 Bin = 0; Bin < 9; Bin += 1)
            {
                Text.Append(' ');
                Text.Append(Heading[Bin].ToString("0.0", CultureInfo.InvariantCulture));
            }

            Text.AppendLine();
            Text.AppendLine("curve_bins_m <8 8-15 15-30 30-60 60-120 >=120");
            Text.Append("curve_m");
            for (Int32 Bin = 0; Bin < 6; Bin += 1)
            {
                Text.Append(' ');
                Text.Append(Curve[Bin].ToString("0.0", CultureInfo.InvariantCulture));
            }

            Text.AppendLine();
        }

        /// <summary>
        /// Histogram of the cells the plan credits, and the cells a lane sweeps that no haul lists.
        /// </summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Hits">Raster hits.</param>
        /// <param name="AnyCredit">Cells listed on any cut or fill.</param>
        /// <param name="Cell">Cell side in metres.</param>
        private static void WritePlanHistogram
            (
            StringBuilder Text,
            List<Hit>[] Hits,
            HashSet<(Int32 Bx, Int32 By)> AnyCredit,
            Double Cell
            )
        {
            Int32[] Bins = new Int32[5];
            Double[] BinBcy = new Double[5];
            Int32[] AxisBins = new Int32[5];
            Int32[] DiagBins = new Int32[5];
            Double Under30Bcy = 0.0;
            Double CreditedBcy = 0.0;
            Double OverBcy = 0.0;
            Int32 Credited = 0;
            Dictionary<(Int32 Bx, Int32 By), Hit> Miss = new Dictionary<(Int32 Bx, Int32 By), Hit>();
            Double Factor = Cell * Cell * M3_TO_CY;
            for (Int32 Slot = 0; Slot < Hits.Length; Slot += 1)
            {
                List<Hit>? List = Hits[Slot];
                if (List == null)
                {
                    continue;
                }

                for (Int32 Index = 0; Index < List.Count; Index += 1)
                {
                    Hit Hit = List[Index];
                    if (Hit.Credited)
                    {
                        Int32 Bin = FractionBin(Hit.Fraction);
                        Bins[Bin] += 1;
                        Double Bcy = Hit.DepthM * Factor;
                        BinBcy[Bin] += Bcy;
                        CreditedBcy += Bcy;
                        Credited += 1;
                        if (Hit.Fraction < 0.30)
                        {
                            Under30Bcy += Bcy;
                        }

                        OverBcy += Hit.DepthM * (1.0 - Hit.Fraction) * Factor;
                        if (Hit.HeadingDeg < 15.0)
                        {
                            AxisBins[Bin] += 1;
                        }
                        else if (Hit.HeadingDeg >= 30.0)
                        {
                            DiagBins[Bin] += 1;
                        }
                    }
                    else if (!AnyCredit.Contains((Hit.Bx, Hit.By)) && (Hit.Fraction > 0.0))
                    {
                        (Int32 Bx, Int32 By) Key = (Hit.Bx, Hit.By);
                        if (!Miss.TryGetValue(Key, out Hit Have) || (Hit.Fraction > Have.Fraction))
                        {
                            Miss[Key] = Hit;
                        }
                    }
                }
            }

            Text.AppendLine("credited_cells=" + Credited.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("hist_counts <10 10-30 30-50 50-90 >90");
            Text.Append("hist");
            for (Int32 Bin = 0; Bin < 5; Bin += 1)
            {
                Text.Append(' ');
                Text.Append(Bins[Bin].ToString(CultureInfo.InvariantCulture));
            }

            Text.AppendLine();
            Text.Append("hist_bcy");
            for (Int32 Bin = 0; Bin < 5; Bin += 1)
            {
                Text.Append(' ');
                Text.Append(BinBcy[Bin].ToString("0.0", CultureInfo.InvariantCulture));
            }

            Text.AppendLine();
            Text.Append("hist_axis");
            for (Int32 Bin = 0; Bin < 5; Bin += 1)
            {
                Text.Append(' ');
                Text.Append(AxisBins[Bin].ToString(CultureInfo.InvariantCulture));
            }

            Text.AppendLine();
            Text.Append("hist_diagonal");
            for (Int32 Bin = 0; Bin < 5; Bin += 1)
            {
                Text.Append(' ');
                Text.Append(DiagBins[Bin].ToString(CultureInfo.InvariantCulture));
            }

            Text.AppendLine();
            Text.AppendLine("credited_bcy=" + CreditedBcy.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("credited_bcy_swept_under_30=" + Under30Bcy.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("overcredit_bcy_unswept_part=" + OverBcy.ToString("0.0", CultureInfo.InvariantCulture));
            Int32 Miss30 = 0;
            Int32 Miss50 = 0;
            Double Miss30Bcy = 0.0;
            Double Miss50Bcy = 0.0;
            Double MissSweptBcy = 0.0;
            foreach (Hit Hit in Miss.Values)
            {
                Double Full = Hit.DepthM * Factor;
                Double Part = Hit.DepthM * Hit.Fraction * Factor;
                if (Hit.Fraction >= 0.30)
                {
                    Miss30 += 1;
                    Miss30Bcy += Full;
                    MissSweptBcy += Part;
                }

                if (Hit.Fraction >= 0.50)
                {
                    Miss50 += 1;
                    Miss50Bcy += Full;
                }
            }

            Text.AppendLine("never_credited_cells_ge_30=" + Miss30.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("never_credited_cells_ge_50=" + Miss50.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("never_credited_full_cell_bcy_ge_30=" + Miss30Bcy.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("never_credited_swept_bcy_ge_30=" + MissSweptBcy.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("never_credited_full_cell_bcy_ge_50=" + Miss50Bcy.ToString("0.0", CultureInfo.InvariantCulture));
        }

        /// <summary>One way of painting depth onto the 2 ft points.</summary>
        private sealed class Score
        {
            /// <summary>Simulated cut, in BCY.</summary>
            public Double SimCut;

            /// <summary>Simulated fill, in BCY.</summary>
            public Double SimFill;

            /// <summary>Sum of absolute cut-depth misses, in BCY.</summary>
            public Double AbsCut;

            /// <summary>Sum of absolute fill-depth misses, in BCY.</summary>
            public Double AbsFill;

            /// <summary>Sum of squared elevation misses, in square millimetres.</summary>
            public Double SumSq;

            /// <summary>Largest absolute elevation miss, in millimetres.</summary>
            public Double MaxMm;

            /// <summary>Touched points more than 10 mm off the physical blade.</summary>
            public Int32 Over10;

            /// <summary>Touched points more than 25 mm off the physical blade.</summary>
            public Int32 Over25;

            /// <summary>Points where this rule or the blade moved soil.</summary>
            public Int32 Touched;

            /// <summary>Signed cut error in each 5° heading bin, in BCY.</summary>
            public Double[] BinCut = new Double[9];

            /// <summary>Signed fill error in each 5° heading bin, in BCY.</summary>
            public Double[] BinFill = new Double[9];

            /// <summary>Sum of squared elevation misses in each heading bin.</summary>
            public Double[] BinSq = new Double[9];

            /// <summary>Touched points in each heading bin.</summary>
            public Int32[] BinTouch = new Int32[9];

            /// <summary>Sum of |flag − fraction| over lane-cells.</summary>
            public Double AreaAbs;

            /// <summary>Sum of swept fractions.</summary>
            public Double AreaSwept;

            /// <summary>Sum of credited fractions. The fractional rule stores the swept fraction here.</summary>
            public Double AreaFlag;
        }

        /// <summary>
        /// Scores the published plan, each threshold, the fractional rule, and the heading-aware rule
        /// against the 2 ft points.
        /// </summary>
        /// <param name="Text">Report being built.</param>
        /// <param name="Result">Finished plan. Read for the grid only through the other arguments.</param>
        /// <param name="Field">Survey points.</param>
        /// <param name="Grid">Haul grid.</param>
        /// <param name="Lanes">Lanes used to test a point against the blade.</param>
        /// <param name="Hits">Per-cell hits.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="PointArea">Area of one 2 ft point, in square metres.</param>
        /// <param name="Best">Per-degree threshold. Null skips the heading-aware rule.</param>
        private static void ScoreField
            (
            StringBuilder Text,
            HaulBuilderResult Result,
            AgdField Field,
            Grid Grid,
            List<Lane> Lanes,
            List<Hit>[] Hits,
            Double Half,
            Double PointArea,
            Double[]? Best
            )
        {
            _ = Result;
            Int32 Rules = Thresholds.Length + 3;
            Score[] Scores = new Score[Rules];
            for (Int32 Rule = 0; Rule < Rules; Rule += 1)
            {
                Scores[Rule] = new Score();
            }

            Int32 PlanRule = Thresholds.Length;
            Int32 FractionRule = Thresholds.Length + 1;
            Int32 AwareRule = Thresholds.Length + 2;
            Double BcyFactor = PointArea * M3_TO_CY;
            Double PhysCut = 0.0;
            Double PhysFill = 0.0;
            Int32 Points = 0;
            AccumulateArea(Hits, Scores, PlanRule, FractionRule, AwareRule, Best);
            foreach (AgdPoint Point in Field.Points)
            {
                if (Point.IsBoundary)
                {
                    continue;
                }

                Int32 Bx = (Int32)Math.Floor((Point.Easting - Grid.MinX) / Grid.GridSizeM);
                Int32 By = (Int32)Math.Floor((Point.Northing - Grid.MinY) / Grid.GridSizeM);
                if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height) || !Grid.Valid[By, Bx])
                {
                    continue;
                }

                Points += 1;
                List<Hit>? List = Hits[(By * Grid.Width) + Bx];
                if ((List == null) || (List.Count == 0))
                {
                    continue;
                }

                Double[] SimCut = new Double[Rules];
                Double[] SimFill = new Double[Rules];
                Double[] BinCut = new Double[Rules * 9];
                Double[] BinFill = new Double[Rules * 9];
                Double PointPhysCut = 0.0;
                Double PointPhysFill = 0.0;
                Double[] PointBinPhysCut = new Double[9];
                Double[] PointBinPhysFill = new Double[9];
                for (Int32 Index = 0; Index < List.Count; Index += 1)
                {
                    Hit Hit = List[Index];
                    Boolean Under = ((Hit.Fraction >= 0.999) || ((Hit.Fraction > 0.0) && Covered(Lanes[Hit.Lane], Point.Easting, Point.Northing, Half)));
                    Int32 Bin = HeadingBin(Hit.HeadingDeg);
                    if (Under)
                    {
                        if (Hit.Cut)
                        {
                            PointPhysCut += Hit.DepthM;
                            PointBinPhysCut[Bin] += Hit.DepthM;
                        }
                        else
                        {
                            PointPhysFill += Hit.DepthM;
                            PointBinPhysFill[Bin] += Hit.DepthM;
                        }
                    }

                    for (Int32 Rule = 0; Rule < Rules; Rule += 1)
                    {
                        Double Depth = RuleDepth(Rule, Hit, PlanRule, FractionRule, AwareRule, Best);
                        if (Depth <= 0.0)
                        {
                            continue;
                        }

                        if (Hit.Cut)
                        {
                            SimCut[Rule] += Depth;
                            BinCut[(Rule * 9) + Bin] += Depth;
                        }
                        else
                        {
                            SimFill[Rule] += Depth;
                            BinFill[(Rule * 9) + Bin] += Depth;
                        }
                    }
                }

                PhysCut += PointPhysCut * BcyFactor;
                PhysFill += PointPhysFill * BcyFactor;
                for (Int32 Rule = 0; Rule < Rules; Rule += 1)
                {
                    Score Score = Scores[Rule];
                    Score.SimCut += SimCut[Rule] * BcyFactor;
                    Score.SimFill += SimFill[Rule] * BcyFactor;
                    Score.AbsCut += Math.Abs(SimCut[Rule] - PointPhysCut) * BcyFactor;
                    Score.AbsFill += Math.Abs(SimFill[Rule] - PointPhysFill) * BcyFactor;
                    Double Mm = ((PointPhysCut - SimCut[Rule]) - (PointPhysFill - SimFill[Rule])) * 1000.0;
                    Double Abs = Mm < 0.0 ? -Mm : Mm;
                    Boolean Touched = (PointPhysCut > 0.0) || (PointPhysFill > 0.0) || (SimCut[Rule] > 0.0) || (SimFill[Rule] > 0.0);
                    if (!Touched)
                    {
                        continue;
                    }

                    Score.Touched += 1;
                    Score.SumSq += Mm * Mm;
                    if (Abs > Score.MaxMm)
                    {
                        Score.MaxMm = Abs;
                    }

                    if (Abs > 10.0)
                    {
                        Score.Over10 += 1;
                    }

                    if (Abs > 25.0)
                    {
                        Score.Over25 += 1;
                    }

                    for (Int32 Bin = 0; Bin < 9; Bin += 1)
                    {
                        Double CutMiss = (BinCut[(Rule * 9) + Bin] - PointBinPhysCut[Bin]) * BcyFactor;
                        Double FillMiss = (BinFill[(Rule * 9) + Bin] - PointBinPhysFill[Bin]) * BcyFactor;
                        Score.BinCut[Bin] += CutMiss;
                        Score.BinFill[Bin] += FillMiss;
                        Double BinMm = ((PointBinPhysCut[Bin] - BinCut[(Rule * 9) + Bin])
                            - (PointBinPhysFill[Bin] - BinFill[(Rule * 9) + Bin])) * 1000.0;
                        if ((PointBinPhysCut[Bin] > 0.0) || (PointBinPhysFill[Bin] > 0.0)
                            || (BinCut[(Rule * 9) + Bin] > 0.0) || (BinFill[(Rule * 9) + Bin] > 0.0))
                        {
                            Score.BinSq[Bin] += BinMm * BinMm;
                            Score.BinTouch[Bin] += 1;
                        }
                    }
                }
            }

            Text.AppendLine("survey_points_in_grid=" + Points.ToString(CultureInfo.InvariantCulture));
            Text.AppendLine("physical_cut_bcy=" + PhysCut.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("physical_fill_bcy=" + PhysFill.ToString("0.0", CultureInfo.InvariantCulture));
            Text.AppendLine("rule sim_cut sim_fill signed_cut signed_fill abs_cut abs_fill signed_pct abs_pct rms_mm max_mm over10 over25 touched area_abs area_ratio");
            for (Int32 Rule = 0; Rule < Rules; Rule += 1)
            {
                if ((Rule == AwareRule) && (Best == null))
                {
                    continue;
                }

                Score Score = Scores[Rule];
                Double SignedCut = Score.SimCut - PhysCut;
                Double SignedFill = Score.SimFill - PhysFill;
                Double SignedPct = (PhysCut + PhysFill) > 0.0
                    ? (100.0 * (SignedCut + SignedFill) / (PhysCut + PhysFill))
                    : 0.0;
                Double AbsPct = (PhysCut + PhysFill) > 0.0
                    ? (100.0 * (Score.AbsCut + Score.AbsFill) / (PhysCut + PhysFill))
                    : 0.0;
                Double Rms = (Score.Touched > 0) ? Math.Sqrt(Score.SumSq / Score.Touched) : 0.0;
                Double Ratio = (Score.AreaSwept > 0.0) ? (Score.AreaFlag / Score.AreaSwept) : 0.0;
                Text.AppendLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0} {1:0.0} {2:0.0} {3:0.0} {4:0.0} {5:0.0} {6:0.0} {7:0.0} {8:0.0} {9:0.00} {10:0.0} {11} {12} {13} {14:0.000} {15:0.000}",
                    RuleName(Rule, PlanRule, FractionRule, AwareRule),
                    Score.SimCut,
                    Score.SimFill,
                    SignedCut,
                    SignedFill,
                    Score.AbsCut,
                    Score.AbsFill,
                    SignedPct,
                    AbsPct,
                    Rms,
                    Score.MaxMm,
                    Score.Over10,
                    Score.Over25,
                    Score.Touched,
                    Score.AreaAbs,
                    Ratio));
            }

            Text.AppendLine("heading bins for plan, each threshold, fractional, heading-aware: signed_cut signed_fill rms");
            for (Int32 Rule = 0; Rule < Rules; Rule += 1)
            {
                if ((Rule == AwareRule) && (Best == null))
                {
                    continue;
                }

                Score Score = Scores[Rule];
                for (Int32 Bin = 0; Bin < 9; Bin += 1)
                {
                    Double Rms = (Score.BinTouch[Bin] > 0) ? Math.Sqrt(Score.BinSq[Bin] / Score.BinTouch[Bin]) : 0.0;
                    Text.AppendLine(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0} bin{1} {2:0.0} {3:0.0} {4:0.00} n={5}",
                        RuleName(Rule, PlanRule, FractionRule, AwareRule),
                        Bin * 5,
                        Score.BinCut[Bin],
                        Score.BinFill[Bin],
                        Rms,
                        Score.BinTouch[Bin]));
                }
            }
        }

        /// <summary>Depth a rule paints on one hit. Zero when the rule does not take the cell.</summary>
        /// <param name="Rule">Rule index.</param>
        /// <param name="Hit">Cell-lane hit.</param>
        /// <param name="PlanRule">Index of the published-plan rule.</param>
        /// <param name="FractionRule">Index of the fractional rule.</param>
        /// <param name="AwareRule">Index of the heading-aware rule.</param>
        /// <param name="Best">Per-degree thresholds. Null treats the heading-aware rule as off.</param>
        /// <returns>Depth in metres.</returns>
        private static Double RuleDepth
            (
            Int32 Rule,
            Hit Hit,
            Int32 PlanRule,
            Int32 FractionRule,
            Int32 AwareRule,
            Double[]? Best
            )
        {
            if (Hit.DepthM <= 0.0)
            {
                return 0.0;
            }

            if (Rule == PlanRule)
            {
                return Hit.Credited ? Hit.DepthM : 0.0;
            }

            if (Rule == FractionRule)
            {
                return Hit.DepthM * Hit.Fraction;
            }

            if (Rule == AwareRule)
            {
                if (Best == null)
                {
                    return 0.0;
                }

                Int32 Deg = (Int32)Math.Round(Hit.HeadingDeg);
                if (Deg < 0) Deg = 0;
                if (Deg > 45) Deg = 45;
                return (Hit.Fraction >= Best[Deg]) ? Hit.DepthM : 0.0;
            }

            return (Hit.Fraction >= Thresholds[Rule]) ? Hit.DepthM : 0.0;
        }

        /// <summary>Fills the per-cell area columns of each score.</summary>
        /// <param name="Hits">Raster hits.</param>
        /// <param name="Scores">Scores being filled.</param>
        /// <param name="PlanRule">Published-plan index.</param>
        /// <param name="FractionRule">Fractional-rule index.</param>
        /// <param name="AwareRule">Heading-aware index.</param>
        /// <param name="Best">Per-degree thresholds.</param>
        private static void AccumulateArea
            (
            List<Hit>[] Hits,
            Score[] Scores,
            Int32 PlanRule,
            Int32 FractionRule,
            Int32 AwareRule,
            Double[]? Best
            )
        {
            for (Int32 Slot = 0; Slot < Hits.Length; Slot += 1)
            {
                List<Hit>? List = Hits[Slot];
                if (List == null)
                {
                    continue;
                }

                for (Int32 Index = 0; Index < List.Count; Index += 1)
                {
                    Hit Hit = List[Index];
                    for (Int32 Rule = 0; Rule < Scores.Length; Rule += 1)
                    {
                        Double Mark;
                        if (Rule == PlanRule)
                        {
                            Mark = Hit.Credited ? 1.0 : 0.0;
                        }
                        else if (Rule == FractionRule)
                        {
                            Mark = Hit.Fraction;
                        }
                        else if (Rule == AwareRule)
                        {
                            if (Best == null)
                            {
                                continue;
                            }

                            Int32 Deg = (Int32)Math.Round(Hit.HeadingDeg);
                            if (Deg < 0) Deg = 0;
                            if (Deg > 45) Deg = 45;
                            Mark = (Hit.Fraction >= Best[Deg]) ? 1.0 : 0.0;
                        }
                        else
                        {
                            Mark = (Hit.Fraction >= Thresholds[Rule]) ? 1.0 : 0.0;
                        }

                        Double Miss = Mark - Hit.Fraction;
                        if (Miss < 0.0)
                        {
                            Miss = -Miss;
                        }

                        Scores[Rule].AreaAbs += Miss;
                        Scores[Rule].AreaSwept += Hit.Fraction;
                        Scores[Rule].AreaFlag += Mark;
                    }
                }
            }
        }

        /// <summary>Short name of a scoring rule.</summary>
        /// <param name="Rule">Rule index.</param>
        /// <param name="PlanRule">Published-plan index.</param>
        /// <param name="FractionRule">Fractional-rule index.</param>
        /// <param name="AwareRule">Heading-aware index.</param>
        /// <returns>The name.</returns>
        private static String RuleName
            (
            Int32 Rule,
            Int32 PlanRule,
            Int32 FractionRule,
            Int32 AwareRule
            )
        {
            if (Rule == PlanRule)
            {
                return "plan";
            }

            if (Rule == FractionRule)
            {
                return "fraction";
            }

            if (Rule == AwareRule)
            {
                return "heading";
            }

            return (Thresholds[Rule] * 100.0).ToString("0", CultureInfo.InvariantCulture);
        }

        /// <summary>Histogram bin for a swept fraction.</summary>
        /// <param name="Fraction">Swept fraction from 0 to 1.</param>
        /// <returns>0 under 10%, then 10–30, 30–50, 50–90, and 90% and above.</returns>
        private static Int32 FractionBin
            (
            Double Fraction
            )
        {
            if (Fraction < 0.10) return 0;
            if (Fraction < 0.30) return 1;
            if (Fraction < 0.50) return 2;
            if (Fraction < 0.90) return 3;
            return 4;
        }

        /// <summary>Folds a direction into the 0–45° angle from the nearest grid axis.</summary>
        /// <param name="Radians">Atan2 angle from east.</param>
        /// <returns>Degrees from 0 to 45.</returns>
        private static Double FoldDegrees
            (
            Double Radians
            )
        {
            Double Degrees = Math.Abs(Radians * 180.0 / Math.PI);
            Degrees %= 180.0;
            if (Degrees > 90.0)
            {
                Degrees = 180.0 - Degrees;
            }

            Double FromAxis = (Degrees <= 45.0) ? Degrees : (90.0 - Degrees);
            if (FromAxis < 0.0)
            {
                return 0.0;
            }

            return (FromAxis > 45.0) ? 45.0 : FromAxis;
        }

        /// <summary>5° bin of a folded heading. 40–45° is the last bin.</summary>
        /// <param name="Folded">Heading folded into 0–45°.</param>
        /// <returns>Bin 0 through 8.</returns>
        private static Int32 HeadingBin
            (
            Double Folded
            )
        {
            Int32 Bin = (Int32)(Folded / 5.0);
            if (Bin < 0)
            {
                return 0;
            }

            return (Bin > 8) ? 8 : Bin;
        }

        /// <summary>Distance between two points.</summary>
        /// <param name="A">First point.</param>
        /// <param name="B">Second point.</param>
        /// <returns>Metres.</returns>
        private static Double Distance
            (
            (Double X, Double Y) A,
            (Double X, Double Y) B
            )
        {
            Double Dx = A.X - B.X;
            Double Dy = A.Y - B.Y;
            return Math.Sqrt((Dx * Dx) + (Dy * Dy));
        }

        /// <summary>Median east and north spacing of the survey, in metres.</summary>
        /// <param name="Points">Grade points.</param>
        /// <returns>The two spacings. A thin sample falls back to 1.9989 ft.</returns>
        private static (Double EastM, Double NorthM) LatticeSpacing
            (
            List<AgdPoint> Points
            )
        {
            const Double Bin = 2.0;
            Dictionary<(Int32 X, Int32 Y), List<Int32>> Bins = new Dictionary<(Int32 X, Int32 Y), List<Int32>>();
            // Every point goes in a bin. A subsampled bin makes the neighbour two spacings away.
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                (Int32 X, Int32 Y) Key = (
                    (Int32)Math.Floor(Points[Index].Easting / Bin),
                    (Int32)Math.Floor(Points[Index].Northing / Bin));
                if (!Bins.TryGetValue(Key, out List<Int32>? Bucket))
                {
                    Bucket = new List<Int32>();
                    Bins[Key] = Bucket;
                }

                Bucket.Add(Index);
            }

            List<Double> East = new List<Double>();
            List<Double> North = new List<Double>();
            Int32 QueryStep = Math.Max(1, Points.Count / 8000);
            for (Int32 Index = 0; Index < Points.Count; Index += QueryStep)
            {
                Int32 Cx = (Int32)Math.Floor(Points[Index].Easting / Bin);
                Int32 Cy = (Int32)Math.Floor(Points[Index].Northing / Bin);
                Double Best = Double.MaxValue;
                Double BestDx = 0.0;
                Double BestDy = 0.0;
                for (Int32 Oy = -1; Oy <= 1; Oy += 1)
                {
                    for (Int32 Ox = -1; Ox <= 1; Ox += 1)
                    {
                        if (!Bins.TryGetValue((Cx + Ox, Cy + Oy), out List<Int32>? Bucket))
                        {
                            continue;
                        }

                        for (Int32 Other = 0; Other < Bucket.Count; Other += 1)
                        {
                            Int32 At = Bucket[Other];
                            if (At == Index)
                            {
                                continue;
                            }

                            Double Dx = Points[At].Easting - Points[Index].Easting;
                            Double Dy = Points[At].Northing - Points[Index].Northing;
                            Double Dist = (Dx * Dx) + (Dy * Dy);
                            if (Dist < Best)
                            {
                                Best = Dist;
                                BestDx = Dx;
                                BestDy = Dy;
                            }
                        }
                    }
                }

                if (Best >= 4.0)
                {
                    continue;
                }

                if (Math.Abs(BestDx) >= Math.Abs(BestDy))
                {
                    East.Add(Math.Abs(BestDx));
                }
                else
                {
                    North.Add(Math.Abs(BestDy));
                }
            }

            Double Fallback = 1.9989 * 0.3048;
            return (MedianOr(East, Fallback), MedianOr(North, Fallback));
        }

        /// <summary>Median of a list, or the fallback when the list is short.</summary>
        /// <param name="Values">Samples.</param>
        /// <param name="Fallback">Value used when fewer than 20 samples exist.</param>
        /// <returns>The median.</returns>
        private static Double MedianOr
            (
            List<Double> Values,
            Double Fallback
            )
        {
            if (Values.Count < 20)
            {
                return Fallback;
            }

            Values.Sort();
            return Values[Values.Count / 2];
        }

        /// <summary>Writes a text file and creates the folder.</summary>
        /// <param name="Path">Destination.</param>
        /// <param name="Body">Text.</param>
        private static void WriteText
            (
            String Path,
            String Body
            )
        {
            String? Folder = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(Path));
            if (!String.IsNullOrEmpty(Folder))
            {
                Directory.CreateDirectory(Folder);
            }

            File.WriteAllText(Path, Body, new UTF8Encoding(false));
        }

        /// <summary>Reads a required flag.</summary>
        /// <param name="Args">Argument list.</param>
        /// <param name="Flag">Flag including the dashes.</param>
        /// <returns>The value.</returns>
        private static String Required
            (
            String[] Args,
            String Flag
            )
        {
            String? Value = Optional(Args, Flag);
            if (String.IsNullOrWhiteSpace(Value))
            {
                throw new ArgumentException("Missing " + Flag);
            }

            return Value;
        }

        /// <summary>Reads an optional flag.</summary>
        /// <param name="Args">Argument list.</param>
        /// <param name="Flag">Flag including the dashes.</param>
        /// <returns>The value, or null.</returns>
        private static String? Optional
            (
            String[] Args,
            String Flag
            )
        {
            for (Int32 Index = 0; Index < Args.Length - 1; Index += 1)
            {
                if (String.Equals(Args[Index], Flag, StringComparison.OrdinalIgnoreCase))
                {
                    return Args[Index + 1];
                }
            }

            return null;
        }
    }
}

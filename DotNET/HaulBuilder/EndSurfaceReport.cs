using System.Globalization;
using System.Text;

namespace HaulBuilder
{
    /// <summary>
    /// Deviation of the planned end surface from the design, and a roughness of that deviation.
    /// Built from the published hauls. Planning does not read it.
    /// </summary>
    public sealed class EndSurfaceReport
    {
        /// <summary>Comment for a cell on the design, within the on-grade slack.</summary>
        internal const String STATUS_SCRAPER_DONE = "scraper-done";

        /// <summary>Comment for a cell inside the band but off the design.</summary>
        internal const String STATUS_LAND_PLANE = "land plane";

        /// <summary>Comment for a cell beyond the band or the finish tolerance that the plan did not finish.</summary>
        internal const String STATUS_RESIDUE = "residue not planned";

        /// <summary>Comment for a road or pad cell.</summary>
        internal const String STATUS_ROAD = "road";

        /// <summary>
        /// Absolute deviation at or under this, in millimetres, is treated as on grade.
        /// It matches the slack the road finish check already ignores.
        /// </summary>
        private const Double ON_GRADE_MM = 0.000001;

        /// <summary>Second band the task asks to count, in millimetres.</summary>
        private const Double BAND_25_MM = 25.0;

        /// <summary>Third band the task asks to count, in millimetres. This is also the default depth cap.</summary>
        private const Double BAND_61_MM = 61.0;

        /// <summary>
        /// Initializes a report. Callers use Measure.
        /// </summary>
        private EndSurfaceReport
            (
            )
        {
        }

        /// <summary>Gets how many valid cells were scored.</summary>
        public Int32 ValidCells { get; private set; }

        /// <summary>Gets cells whose absolute deviation is inside the on-grade slack.</summary>
        public Int32 OnGradeCells { get; private set; }

        /// <summary>Gets the root-mean-square deviation, in millimetres.</summary>
        public Double RmsDeviationMm { get; private set; }

        /// <summary>Gets the largest absolute deviation, in millimetres.</summary>
        public Double MaxAbsDeviationMm { get; private set; }

        /// <summary>
        /// Gets the roughness, in millimetres.
        /// Root-mean-square of the deviation difference across each shared edge of two valid cells.
        /// Each edge is counted once.
        /// </summary>
        public Double RoughnessMm { get; private set; }

        /// <summary>Gets how many edges were used for <see cref="RoughnessMm"/>.</summary>
        public Int32 NeighborPairs { get; private set; }

        /// <summary>Gets cells with absolute deviation greater than the finish tolerance.</summary>
        public Int32 CellsBeyondTolerance { get; private set; }

        /// <summary>Gets cells with absolute deviation greater than 25 mm.</summary>
        public Int32 CellsBeyond25Mm { get; private set; }

        /// <summary>Gets cells with absolute deviation greater than 61 mm.</summary>
        public Int32 CellsBeyond61Mm { get; private set; }

        /// <summary>
        /// Gets the bank volume of cells beyond the finish tolerance, in BCY.
        /// Volume is the absolute elevation error times the cell area.
        /// </summary>
        public Double ResidueBeyondToleranceBcy { get; private set; }

        /// <summary>Gets cells counted in <see cref="ResidueBeyondToleranceBcy"/>. Same as <see cref="CellsBeyondTolerance"/>.</summary>
        public Int32 ResidueBeyondToleranceCells { get; private set; }

        /// <summary>
        /// Gets the bank volume still off grade but inside the finish tolerance, in BCY.
        /// That remainder is land-plane work.
        /// </summary>
        public Double LandPlaneBcy { get; private set; }

        /// <summary>Gets cells counted in <see cref="LandPlaneBcy"/>.</summary>
        public Int32 LandPlaneCells { get; private set; }

        /// <summary>Gets land-plane cut, in bank cubic yards. Planned ground still above the design, inside the band.</summary>
        public Double LandPlaneCutBcy { get; private set; }

        /// <summary>Gets land-plane fill, in bank cubic yards. Planned ground still below the design, inside the band.</summary>
        public Double LandPlaneFillBcy { get; private set; }

        /// <summary>Gets the largest absolute land-plane deviation, in millimetres. Residue is not included.</summary>
        public Double LandPlaneMaxDeviationMm { get; private set; }

        /// <summary>Gets the largest absolute residue deviation, in millimetres. Land plane is not included.</summary>
        public Double ResidueMaxDeviationMm { get; private set; }

        /// <summary>Gets grid rows whose predicted comment is <c>scraper-done</c>.</summary>
        public Int32 StatusScraperDone { get; private set; }

        /// <summary>Gets grid rows whose predicted comment is <c>land plane</c>.</summary>
        public Int32 StatusLandPlane { get; private set; }

        /// <summary>Gets grid rows whose predicted comment is <c>residue not planned</c>.</summary>
        public Int32 StatusResidue { get; private set; }

        /// <summary>Gets grid rows whose predicted comment is <c>road</c>.</summary>
        public Int32 StatusRoad { get; private set; }

        /// <summary>Gets residue cut, in bank cubic yards. Planned ground still above the band.</summary>
        public Double ResidueCutBcy { get; private set; }

        /// <summary>Gets residue fill, in bank cubic yards. Planned ground still below the band.</summary>
        public Double ResidueFillBcy { get; private set; }

        /// <summary>Gets the sum of published cut-cell volumes, in bank cubic yards.</summary>
        public Double CutBcy { get; private set; }

        /// <summary>Gets the sum of published fill-cell volumes, in bank cubic yards. This is the elevation placed, not loose volume.</summary>
        public Double DumpedBcy { get; private set; }

        /// <summary>Gets the mean of each haul's load as a percent of the bowl. Zero when the bowl is not positive.</summary>
        public Double MeanLoadPercent { get; private set; }

        /// <summary>Gets hauls that cut at least one cell and dump on none.</summary>
        public Int32 HaulsWithCutAndNoDump { get; private set; }

        /// <summary>
        /// Stores <see cref="HaulBuilderResult.EndSurface"/>.
        /// A run with no grid leaves the report null.
        /// </summary>
        /// <param name="Result">Finished or failed run. Not null.</param>
        public static void Attach
            (
            HaulBuilderResult Result
            )
        {
            if (Result == null)
            {
                throw new ArgumentNullException(nameof(Result));
            }

            if (Result.Grid == null)
            {
                Result.EndSurface = null;
                return;
            }

            Double Bowl = BowlBcy(Result.Options);
            Double Tolerance = Result.Options?.ToleranceMm ?? 0.0;
            Double GradeBand = Result.Options?.GradeToleranceMm ?? 0.0;
            Result.EndSurface = Measure(
                Result.Grid,
                Result.Route?.OrderedPasses,
                Tolerance,
                Bowl,
                Result.RoadPads,
                GradeBand,
                Result.WallSafe?.WithheldCells);
        }

        /// <summary>
        /// Scores one grid. Passes are optional: with none, the score is the survey against the design.
        /// </summary>
        /// <param name="Grid">Survey in <see cref="Grid.Existing"/> and design in <see cref="Grid.Target"/>.</param>
        /// <param name="Passes">Published hauls. Null means the survey is the end surface.</param>
        /// <param name="ToleranceMm">Finish tolerance in millimetres.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards, for the mean load. Zero skips the percent.</param>
        /// <returns>The deviation report.</returns>
        public static EndSurfaceReport Measure
            (
            Grid Grid,
            IReadOnlyList<Pass>? Passes,
            Double ToleranceMm,
            Double BowlBcy
            )
        {
            return Measure(Grid, Passes, ToleranceMm, BowlBcy, Roads: null);
        }

        /// <summary>
        /// Scores one grid, including road-stage blade moves when a road surface is supplied.
        /// The blade lists are not scraper hauls. The road finish check applies them after the hauls.
        /// </summary>
        /// <param name="Grid">Survey and design.</param>
        /// <param name="Passes">Published hauls.</param>
        /// <param name="ToleranceMm">Finish tolerance in millimetres.</param>
        /// <param name="BowlBcy">Bowl capacity in bank cubic yards.</param>
        /// <param name="Roads">Road surface whose blade moves belong on the end surface. Null when the run built no road.</param>
        /// <param name="GradeBandMm">Grade band in millimetres. Zero keeps the finish tolerance as the land-plane line.</param>
        /// <param name="Withhold">Haul cells left on the survey because the published lane no longer covers them. Null withholds nothing.</param>
        /// <returns>The deviation report.</returns>
        internal static EndSurfaceReport Measure
            (
            Grid Grid,
            IReadOnlyList<Pass>? Passes,
            Double ToleranceMm,
            Double BowlBcy,
            RoadPadSurface? Roads,
            Double GradeBandMm = 0.0,
            HashSet<(Int32 Bx, Int32 By)>? Withhold = null
            )
        {
            if (Grid == null)
            {
                throw new ArgumentNullException(nameof(Grid));
            }

            Double[,] End = Replay(Grid, Passes, Roads, Withhold);
            EndSurfaceReport Report = new EndSurfaceReport();
            AccumulateHauls(Report, Grid, Passes, BowlBcy);
            AccumulateSurface(Report, Grid, End, ToleranceMm, GradeBandMm, Roads);
            return Report;
        }

        /// <summary>
        /// Writes the planned end surface as an AGD.
        /// Benchmark rows are copied from the source file. Then one 3GRD row per valid cell.
        /// Existing is the planned elevation. Proposed is the design. Cut-fill is proposed minus existing.
        /// </summary>
        /// <param name="Result">Run whose grid and published hauls are written. The grid is not changed.</param>
        /// <param name="DestinationPath">AGD file to create. The parent folder is created.</param>
        public static void WriteAgd
            (
            HaulBuilderResult Result,
            String DestinationPath
            )
        {
            if (Result == null)
            {
                throw new ArgumentNullException(nameof(Result));
            }

            if (Result.Grid == null)
            {
                throw new InvalidOperationException("The run has no grid, so the end surface cannot be written.");
            }

            if (String.IsNullOrWhiteSpace(DestinationPath))
            {
                throw new ArgumentException("The predicted AGD path is required.", nameof(DestinationPath));
            }

            String? SourcePath = Result.Options?.AgdPath;
            if (String.IsNullOrWhiteSpace(SourcePath) || !File.Exists(SourcePath))
            {
                throw new InvalidOperationException("The source AGD is required so benchmark rows can be copied.");
            }

            Grid Grid = Result.Grid;
            Double[,] End = Replay(Grid, Result.Route?.OrderedPasses, Result.RoadPads, Result.WallSafe?.WithheldCells);
            Double Tolerance = Result.Options?.ToleranceMm ?? 0.0;
            Double GradeBand = Result.Options?.GradeToleranceMm ?? 0.0;
            String[] Source = File.ReadAllLines(SourcePath);
            String Header = (Source.Length > 0)
                ? Source[0]
                : "Latitude (deg), Longitude (deg), Elevation Existing(m), Elevation Proposed(m), CutFill(m), Code, Comments";
            List<String> Lines = new List<String>
            {
                Header,
            };
            for (Int32 Row = 1; Row < Source.Length; Row += 1)
            {
                // Benchmarks stay in the source's own words so a surveyor can still find them.
                if (IsBenchmark(Source[Row]))
                {
                    Lines.Add(Source[Row]);
                }
            }

            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    Double Planned = End[By, Bx];
                    Double Design = Grid.Target[By, Bx];
                    if (Double.IsNaN(Planned) || Double.IsNaN(Design))
                    {
                        continue;
                    }

                    (Double Lat, Double Lon) Geographic = Agd.LatLonFromUtm(
                        Grid.CenterX[By, Bx],
                        Grid.CenterY[By, Bx],
                        Grid.Zone,
                        Grid.IsNorthern);
                    Double CutFill = Design - Planned;
                    String Status = CellStatus(
                        Planned,
                        Design,
                        Tolerance,
                        GradeBand,
                        IsRoadCell(Result.RoadPads, By, Bx));
                    Lines.Add(String.Format(
                        CultureInfo.InvariantCulture,
                        "{0:0.00000000}, {1:0.00000000}, {2:0.000000}, {3:0.000000}, {4:0.000000}, 3GRD, {5}",
                        Geographic.Lat,
                        Geographic.Lon,
                        Planned,
                        Design,
                        CutFill,
                        Status));
                }
            }

            String? Folder = Path.GetDirectoryName(Path.GetFullPath(DestinationPath));
            if (!String.IsNullOrEmpty(Folder))
            {
                Directory.CreateDirectory(Folder);
            }

            File.WriteAllLines(DestinationPath, Lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        /// <summary>
        /// Copies the survey and applies published cuts, fills, and any road blade moves.
        /// Cut lowers the ground. Fill raises it. The survey grid is not written.
        /// </summary>
        /// <param name="Grid">Survey elevations.</param>
        /// <param name="Passes">Published hauls. Null applies nothing.</param>
        /// <param name="Roads">Blade moves applied after the hauls. Null applies none.</param>
        /// <param name="Withhold">Haul cells skipped so they stay as residue. Null skips none. Road cells are not withheld.</param>
        /// <returns>Planned end elevation, same shape as the survey.</returns>
        private static Double[,] Replay
            (
            Grid Grid,
            IReadOnlyList<Pass>? Passes,
            RoadPadSurface? Roads,
            HashSet<(Int32 Bx, Int32 By)>? Withhold = null
            )
        {
            Double[,] End = (Double[,])Grid.Existing.Clone();
            if (Passes != null)
            {
                for (Int32 Index = 0; Index < Passes.Count; Index += 1)
                {
                    Pass? Trip = Passes[Index];
                    if (Trip == null)
                    {
                        continue;
                    }

                    // A cell the curved or shifted lane no longer covers stays on the haul
                    // and is left on the end surface as residue.
                    Apply(End, Grid, Trip.CutCells, -1.0, Withhold);
                    Apply(End, Grid, Trip.FillCells, 1.0, Withhold);
                }
            }

            if (Roads != null)
            {
                Apply(End, Grid, Roads.BladeCuts, -1.0);
                Apply(End, Grid, Roads.BladeFills, 1.0);
            }

            return End;
        }

        /// <summary>
        /// Adds a signed depth onto cells that sit on the grid and have a number.
        /// </summary>
        /// <param name="End">Elevation being updated.</param>
        /// <param name="Grid">Grid size used to reject a cell outside the array.</param>
        /// <param name="Cells">Cells and depths. Null is ignored.</param>
        /// <param name="Sign">-1 for cut, +1 for fill.</param>
        /// <param name="Withhold">Cells left unchanged. Null changes every listed cell.</param>
        private static void Apply
            (
            Double[,] End,
            Grid Grid,
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells,
            Double Sign,
            HashSet<(Int32 Bx, Int32 By)>? Withhold = null
            )
        {
            if (Cells == null)
            {
                return;
            }

            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                ((Int32 Bx, Int32 By) Cell, Double DepthM) Entry = Cells[Index];
                if ((Withhold != null) && Withhold.Contains(Entry.Cell))
                {
                    continue;
                }
                if ((Entry.Cell.Bx < 0)
                    || (Entry.Cell.By < 0)
                    || (Entry.Cell.Bx >= Grid.Width)
                    || (Entry.Cell.By >= Grid.Height))
                {
                    continue;
                }

                Double Elevation = End[Entry.Cell.By, Entry.Cell.Bx];
                if (Double.IsNaN(Elevation) || Double.IsNaN(Entry.DepthM))
                {
                    continue;
                }

                End[Entry.Cell.By, Entry.Cell.Bx] = Elevation + (Sign * Entry.DepthM);
            }
        }

        /// <summary>
        /// Sums haul volumes and the mean load. This does not touch the surface.
        /// </summary>
        /// <param name="Report">Report being filled.</param>
        /// <param name="Grid">Cell area.</param>
        /// <param name="Passes">Published hauls.</param>
        /// <param name="Bowl">Bowl in bank cubic yards.</param>
        private static void AccumulateHauls
            (
            EndSurfaceReport Report,
            Grid Grid,
            IReadOnlyList<Pass>? Passes,
            Double Bowl
            )
        {
            if ((Passes == null) || (Passes.Count == 0))
            {
                return;
            }

            Double AreaFactor = Grid.AreaM2 * Constants.M3_TO_CY;
            Double LoadSum = 0.0;
            Int32 LoadCount = 0;
            for (Int32 Index = 0; Index < Passes.Count; Index += 1)
            {
                Pass? Trip = Passes[Index];
                if (Trip == null)
                {
                    continue;
                }

                Report.CutBcy += Volume(Trip.CutCells, AreaFactor);
                Report.DumpedBcy += Volume(Trip.FillCells, AreaFactor);
                Int32 Cuts = Trip.CutCells?.Count ?? 0;
                Int32 Fills = Trip.FillCells?.Count ?? 0;
                if ((Cuts > 0) && (Fills == 0))
                {
                    Report.HaulsWithCutAndNoDump += 1;
                }

                if (Bowl > 0.0)
                {
                    LoadSum += 100.0 * Trip.LoadBcy / Bowl;
                    LoadCount += 1;
                }
            }

            if (LoadCount > 0)
            {
                Report.MeanLoadPercent = LoadSum / LoadCount;
            }
        }

        /// <summary>
        /// Scores every valid cell and each edge to the east and to the north.
        /// Deviation is planned elevation minus the design target, in millimetres.
        /// </summary>
        /// <param name="Report">Report being filled.</param>
        /// <param name="Grid">Validity mask and the design target.</param>
        /// <param name="End">Planned end elevation.</param>
        /// <param name="ToleranceMm">Finish tolerance in millimetres. Road cells always use this.</param>
        /// <param name="GradeBandMm">Grade band in millimetres. Zero uses <paramref name="ToleranceMm"/> on every cell.</param>
        /// <param name="Roads">Road surface. Null when the run built no road.</param>
        private static void AccumulateSurface
            (
            EndSurfaceReport Report,
            Grid Grid,
            Double[,] End,
            Double ToleranceMm,
            Double GradeBandMm,
            RoadPadSurface? Roads
            )
        {
            Double SumSq = 0.0;
            Double EdgeSq = 0.0;
            Int32 Edges = 0;
            Double MaxAbs = 0.0;
            Double CellBcyPerMetre = Grid.AreaM2 * Constants.M3_TO_CY;
            Double PlaneMax = 0.0;
            Double[] RowMm = new Double[Grid.Width];
            Boolean[] RowOk = new Boolean[Grid.Width];
            Double[] PreviousMm = new Double[Grid.Width];
            Boolean[] PreviousOk = new Boolean[Grid.Width];

            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                Array.Clear(RowOk);
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    Double Planned = End[By, Bx];
                    Double Design = Grid.Target[By, Bx];
                    if (Double.IsNaN(Planned) || Double.IsNaN(Design))
                    {
                        continue;
                    }

                    Double Mm = (Planned - Design) * Constants.MILLIMETERS_PER_METER;
                    Double Abs = Math.Abs(Mm);
                    Report.ValidCells += 1;
                    SumSq += Mm * Mm;
                    if (Abs > MaxAbs)
                    {
                        MaxAbs = Abs;
                    }

                    // Road cells stay on the finish tolerance. Open field uses the grade band when it is on.
                    Double LimitMm = ToleranceMm;
                    if ((GradeBandMm > 0.0) && !IsRoadCell(Roads, By, Bx))
                    {
                        LimitMm = GradeBandMm;
                    }

                    Double Volume = (Abs / Constants.MILLIMETERS_PER_METER) * CellBcyPerMetre;
                    // A cell inside the limit is done for the scraper. What remains is the land plane.
                    if (Abs <= ON_GRADE_MM)
                    {
                        Report.OnGradeCells += 1;
                    }
                    else if (Abs > LimitMm)
                    {
                        Report.CellsBeyondTolerance += 1;
                        Report.ResidueBeyondToleranceCells += 1;
                        Report.ResidueBeyondToleranceBcy += Volume;
                        if (Abs > Report.ResidueMaxDeviationMm)
                        {
                            Report.ResidueMaxDeviationMm = Abs;
                        }

                        if (Mm > 0.0)
                        {
                            Report.ResidueCutBcy += Volume;
                        }
                        else
                        {
                            Report.ResidueFillBcy += Volume;
                        }
                    }
                    else
                    {
                        Report.LandPlaneCells += 1;
                        Report.LandPlaneBcy += Volume;
                        if (Abs > PlaneMax)
                        {
                            PlaneMax = Abs;
                        }

                        if (Mm > 0.0)
                        {
                            Report.LandPlaneCutBcy += Volume;
                        }
                        else
                        {
                            Report.LandPlaneFillBcy += Volume;
                        }
                    }

                    String Status = CellStatus(Planned, Design, ToleranceMm, GradeBandMm, IsRoadCell(Roads, By, Bx));
                    if (String.Equals(Status, STATUS_ROAD, StringComparison.Ordinal))
                    {
                        Report.StatusRoad += 1;
                    }
                    else if (String.Equals(Status, STATUS_SCRAPER_DONE, StringComparison.Ordinal))
                    {
                        Report.StatusScraperDone += 1;
                    }
                    else if (String.Equals(Status, STATUS_LAND_PLANE, StringComparison.Ordinal))
                    {
                        Report.StatusLandPlane += 1;
                    }
                    else
                    {
                        Report.StatusResidue += 1;
                    }

                    if (Abs > BAND_25_MM)
                    {
                        Report.CellsBeyond25Mm += 1;
                    }

                    if (Abs > BAND_61_MM)
                    {
                        Report.CellsBeyond61Mm += 1;
                    }

                    RowMm[Bx] = Mm;
                    RowOk[Bx] = true;
                    if ((Bx > 0) && RowOk[Bx - 1])
                    {
                        Double Diff = Mm - RowMm[Bx - 1];
                        EdgeSq += Diff * Diff;
                        Edges += 1;
                    }

                    if (PreviousOk[Bx])
                    {
                        Double Diff = Mm - PreviousMm[Bx];
                        EdgeSq += Diff * Diff;
                        Edges += 1;
                    }
                }

                Double[] SwapMm = PreviousMm;
                Boolean[] SwapOk = PreviousOk;
                PreviousMm = RowMm;
                PreviousOk = RowOk;
                RowMm = SwapMm;
                RowOk = SwapOk;
            }

            Report.MaxAbsDeviationMm = MaxAbs;
            Report.LandPlaneMaxDeviationMm = PlaneMax;
            Report.NeighborPairs = Edges;
            if (Report.ValidCells > 0)
            {
                Report.RmsDeviationMm = Math.Sqrt(SumSq / Report.ValidCells);
            }

            if (Edges > 0)
            {
                Report.RoughnessMm = Math.Sqrt(EdgeSq / Edges);
            }
        }

        /// <summary>
        /// Predicted-surface comment for one grid cell.
        /// A road cell is <c>road</c>. A cell on the design is <c>scraper-done</c>.
        /// A cell inside the band but off the design is <c>land plane</c>.
        /// A cell beyond the band, or beyond the finish tolerance when the band is off, is <c>residue not planned</c>.
        /// </summary>
        /// <param name="Planned">Planned elevation in metres.</param>
        /// <param name="Design">Design elevation in metres.</param>
        /// <param name="ToleranceMm">Finish tolerance in millimetres.</param>
        /// <param name="GradeBandMm">Grade band in millimetres. Zero uses the finish tolerance.</param>
        /// <param name="Road">True when the cell is a road or pad cell.</param>
        /// <returns>The comment text.</returns>
        private static String CellStatus
            (
            Double Planned,
            Double Design,
            Double ToleranceMm,
            Double GradeBandMm,
            Boolean Road
            )
        {
            if (Road)
            {
                return STATUS_ROAD;
            }

            Double Abs = Math.Abs((Planned - Design) * Constants.MILLIMETERS_PER_METER);
            Double LimitMm = ToleranceMm;
            if (GradeBandMm > 0.0)
            {
                LimitMm = GradeBandMm;
            }

            if (Abs <= ON_GRADE_MM)
            {
                return STATUS_SCRAPER_DONE;
            }

            if (Abs <= LimitMm)
            {
                return STATUS_LAND_PLANE;
            }

            return STATUS_RESIDUE;
        }

        /// <summary>
        /// True when the finish check holds this cell to the road tolerance.
        /// </summary>
        /// <param name="Roads">Road surface. Null is open field.</param>
        /// <param name="By">Row.</param>
        /// <param name="Bx">Column.</param>
        /// <returns>True for a pan cell or an owned road or pad cell.</returns>
        private static Boolean IsRoadCell
            (
            RoadPadSurface? Roads,
            Int32 By,
            Int32 Bx
            )
        {
            if (Roads == null)
            {
                return false;
            }

            if ((By < 0) || (Bx < 0) || (By >= Roads.PanM.GetLength(0)) || (Bx >= Roads.PanM.GetLength(1)))
            {
                return false;
            }

            return (Roads.PanM[By, Bx] > 1e-5) || (Roads.OwnerIndex[By, Bx] >= 0);
        }

        /// <summary>Sums bank volume of a cell list.</summary>
        /// <param name="Cells">Cells and depths. Null is zero.</param>
        /// <param name="AreaFactor">Bank cubic yards per metre of depth.</param>
        /// <returns>Volume in bank cubic yards.</returns>
        private static Double Volume
            (
            List<((Int32 Bx, Int32 By) Cell, Double DepthM)>? Cells,
            Double AreaFactor
            )
        {
            if (Cells == null)
            {
                return 0.0;
            }

            Double Sum = 0.0;
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                Sum += Cells[Index].DepthM * AreaFactor;
            }

            return Sum;
        }

        /// <summary>Bowl capacity from the run options, or zero when swell is not usable.</summary>
        /// <param name="Options">Options that carry capacity and swell. Null returns zero.</param>
        /// <returns>Bank cubic yards.</returns>
        private static Double BowlBcy
            (
            HaulBuilderOptions? Options
            )
        {
            if ((Options == null) || (Options.SwellFactor <= 0.0) || !Double.IsFinite(Options.SwellFactor))
            {
                return 0.0;
            }

            return Options.ScraperCapacityLcy / Options.SwellFactor;
        }

        /// <summary>
        /// True when the AGD code column is a benchmark, using the same letters as the parser.
        /// </summary>
        /// <param name="Line">One source row, not the header.</param>
        /// <returns>True for a benchmark row.</returns>
        private static Boolean IsBenchmark
            (
            String Line
            )
        {
            if (String.IsNullOrWhiteSpace(Line))
            {
                return false;
            }

            String[] Parts = Line.Split(',');
            if (Parts.Length <= 5)
            {
                return false;
            }

            String Code = Parts[5].Trim().ToUpperInvariant();
            return Code.Contains("MB", StringComparison.Ordinal) || Code.Contains("BM", StringComparison.Ordinal);
        }
    }
}

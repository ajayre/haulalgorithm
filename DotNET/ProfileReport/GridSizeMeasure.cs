using System.Globalization;
using System.Text;
using System.Text.Json;

using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// Measures haul-grid elevation and volume error, and compares a predicted
    /// end surface with the native survey points. It does not plan a haul.
    /// </summary>
    internal static class GridSizeMeasure
    {
        /// <summary>Design miss the task counts as a 10 mm error, in millimetres.</summary>
        private const Double BAND_10_MM = 10.0;

        /// <summary>Design miss the task counts as a 25 mm error, in millimetres.</summary>
        private const Double BAND_25_MM = 25.0;

        /// <summary>Millimetres in one metre. The library constant is internal to HaulBuilder.</summary>
        private const Double MM_PER_M = 1000.0;

        /// <summary>Half a cell, used the same way the grid places a cell centre.</summary>
        private const Double HALF = 0.5;

        /// <summary>
        /// Bins the field at each requested grid size and writes the volume and elevation table.
        /// </summary>
        /// <param name="Args">Flags: <c>--agd</c>, <c>--out</c>, optional <c>--sizes</c>.</param>
        /// <returns>Zero when the table is written.</returns>
        public static Int32 Sample
            (
            String[] Args
            )
        {
            String AgdPath = Required(Args, "--agd");
            String OutPath = Required(Args, "--out");
            String SizesText = Optional(Args, "--sizes") ?? "2,3,4.25,6,8.5,12";
            if (!File.Exists(AgdPath))
            {
                Console.Error.WriteLine("AGD not found: " + AgdPath);
                return 1;
            }

            AgdField Field = Agd.Parse(Path.GetFullPath(AgdPath));
            (Double EastM, Double NorthM) Spacing = LatticeSpacing(Field.Points);
            Double PointArea = Spacing.EastM * Spacing.NorthM;
            (Double Cut, Double Fill) Native = PointVolumes(Field.Points, PointArea, Constants.DEFAULT_COMPACTION);
            List<GridSampleRow> Rows = new List<GridSampleRow>();
            foreach (String Piece in SizesText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                Double SizeFt = Double.Parse(Piece, CultureInfo.InvariantCulture);
                Rows.Add(MeasureGrid(Field, SizeFt, PointArea, Native));
            }

            GridSampleFile Body = new GridSampleFile
            {
                AgdPath = Path.GetFullPath(AgdPath),
                Points = Field.Points.Count,
                EastSpacingFt = Spacing.EastM / Constants.FEET_TO_METERS,
                NorthSpacingFt = Spacing.NorthM / Constants.FEET_TO_METERS,
                PointAreaM2 = PointArea,
                Compaction = Constants.DEFAULT_COMPACTION,
                NativeCutBcy = Native.Cut,
                NativeFillBcy = Native.Fill,
                NativeImbalance = Balance.RelativeImbalance(Native.Cut, Native.Fill),
                Rows = Rows,
            };
            WriteJson(OutPath, Body);
            Console.WriteLine("Wrote " + Path.GetFullPath(OutPath));
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Native points={0} spacing={1:0.####} x {2:0.####} ft cut={3:0.0} fill={4:0.0} imbalance={5:0.000}",
                Body.Points,
                Body.EastSpacingFt,
                Body.NorthSpacingFt,
                Body.NativeCutBcy,
                Body.NativeFillBcy,
                Body.NativeImbalance));
            foreach (GridSampleRow Row in Rows)
            {
                Console.WriteLine(String.Format(
                    CultureInfo.InvariantCulture,
                    "{0,6:0.##} ft cells={1} cut={2:0.0} fill={3:0.0} designRms={4:0.00} mm max={5:0.00} over10={6:0.000} over25={7:0.000}",
                    Row.GridSizeFt,
                    Row.ValidCells,
                    Row.CutBcy,
                    Row.FillBcy,
                    Row.DesignRmsMm,
                    Row.DesignMaxMm,
                    Row.DesignShareOver10Mm,
                    Row.DesignShareOver25Mm));
            }

            return 0;
        }

        /// <summary>
        /// Interpolates <c>predicted.agd</c> onto the native points and writes the miss against the 2 ft design.
        /// </summary>
        /// <param name="Args">Flags: <c>--agd</c>, <c>--predicted</c>, <c>--grid-ft</c>, <c>--out</c>.</param>
        /// <returns>Zero when the comparison is written.</returns>
        public static Int32 Survey
            (
            String[] Args
            )
        {
            String AgdPath = Required(Args, "--agd");
            String PredictedPath = Required(Args, "--predicted");
            String OutPath = Required(Args, "--out");
            Double GridFt = Double.Parse(Required(Args, "--grid-ft"), CultureInfo.InvariantCulture);
            if (!File.Exists(AgdPath) || !File.Exists(PredictedPath))
            {
                Console.Error.WriteLine("AGD or predicted surface was not found.");
                return 1;
            }

            AgdField Field = Agd.Parse(Path.GetFullPath(AgdPath));
            Grid Grid = GridMath.BuildGrid(
                Field,
                GridFt,
                Constants.DEFAULT_SWELL_FACTOR,
                Constants.DEFAULT_COMPACTION,
                Constants.DEFAULT_MAX_DEPTH_MM);
            Double[,] Planned = new Double[Grid.Height, Grid.Width];
            Boolean[,] HasPlan = new Boolean[Grid.Height, Grid.Width];
            Int32 PredictedRows = 0;
            Int32 Unsnapped = 0;
            Double SnapLimit = Grid.GridSizeM * 0.25;
            foreach ((Double East, Double North, Double Elevation) SamplePoint in ReadPredicted(PredictedPath, Field.Zone, Field.IsNorthern))
            {
                PredictedRows += 1;
                Double Gx = ((SamplePoint.East - Grid.MinX) / Grid.GridSizeM) - HALF;
                Double Gy = ((SamplePoint.North - Grid.MinY) / Grid.GridSizeM) - HALF;
                Int32 Bx = (Int32)Math.Round(Gx);
                Int32 By = (Int32)Math.Round(Gy);
                if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height) || !Grid.Valid[By, Bx])
                {
                    Unsnapped += 1;
                    continue;
                }

                Double Dx = SamplePoint.East - Grid.CenterX[By, Bx];
                Double Dy = SamplePoint.North - Grid.CenterY[By, Bx];
                if (((Dx * Dx) + (Dy * Dy)) > (SnapLimit * SnapLimit))
                {
                    Unsnapped += 1;
                    continue;
                }

                Planned[By, Bx] = SamplePoint.Elevation;
                HasPlan[By, Bx] = true;
            }

            (Double EastM, Double NorthM) Spacing = LatticeSpacing(Field.Points);
            Double PointArea = Spacing.EastM * Spacing.NorthM;
            Double BcyPerMetre = PointArea * Constants.M3_TO_CY;
            Double SumSq = 0.0;
            Double MaxAbs = 0.0;
            Int32 Compared = 0;
            Int32 Over10 = 0;
            Int32 Over25 = 0;
            Int32 Bilinear = 0;
            Int32 Fallback = 0;
            Int32 Missing = 0;
            Double Residue = 0.0;
            Double AllError = 0.0;
            foreach (AgdPoint Point in Field.Points)
            {
                // The planned surface lives on cell centres. A 2 ft point between centres is a bilinear sample.
                (Double Elevation, Boolean BilinearSample, Boolean FoundSample) Hit = Interpolate(Grid, Planned, HasPlan, Point.Easting, Point.Northing);
                if (!Hit.FoundSample)
                {
                    Missing += 1;
                    continue;
                }

                if (Hit.BilinearSample)
                {
                    Bilinear += 1;
                }
                else
                {
                    Fallback += 1;
                }

                Double Mm = (Hit.Elevation - Point.Proposed) * MM_PER_M;
                Double Abs = Math.Abs(Mm);
                Compared += 1;
                SumSq += Mm * Mm;
                if (Abs > MaxAbs)
                {
                    MaxAbs = Abs;
                }

                Double Volume = (Abs / MM_PER_M) * BcyPerMetre;
                AllError += Volume;
                if (Abs > BAND_10_MM)
                {
                    Over10 += 1;
                    Residue += Volume;
                }

                if (Abs > BAND_25_MM)
                {
                    Over25 += 1;
                }
            }

            SurveyRow Row = new SurveyRow
            {
                GridSizeFt = GridFt,
                PredictedRows = PredictedRows,
                UnsnappedRows = Unsnapped,
                ComparedPoints = Compared,
                MissingPoints = Missing,
                BilinearPoints = Bilinear,
                FallbackPoints = Fallback,
                RmsMm = Compared > 0 ? Math.Sqrt(SumSq / Compared) : 0.0,
                MaxMm = MaxAbs,
                ShareOver10Mm = Compared > 0 ? (Double)Over10 / Compared : 0.0,
                ShareOver25Mm = Compared > 0 ? (Double)Over25 / Compared : 0.0,
                PointsOver10Mm = Over10,
                PointsOver25Mm = Over25,
                ResidueBcy = Residue,
                AllErrorBcy = AllError,
                PointAreaM2 = PointArea,
            };
            WriteJson(OutPath, Row);
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Survey {0:0.##} ft rms={1:0.00} mm max={2:0.00} over10={3:0.000} over25={4:0.000} residue={5:0.0} BCY",
                GridFt,
                Row.RmsMm,
                Row.MaxMm,
                Row.ShareOver10Mm,
                Row.ShareOver25Mm,
                Row.ResidueBcy));
            return 0;
        }

        /// <summary>
        /// Scores one grid against the native points and against the native point volumes.
        /// </summary>
        /// <param name="Field">Parsed survey. Not null.</param>
        /// <param name="SizeFt">Cell edge in feet.</param>
        /// <param name="PointArea">Square metres represented by one native point.</param>
        /// <param name="Native">Cut and fill demand of the native points, in BCY.</param>
        /// <returns>One table row.</returns>
        private static GridSampleRow MeasureGrid
            (
            AgdField Field,
            Double SizeFt,
            Double PointArea,
            (Double Cut, Double Fill) Native
            )
        {
            Grid Grid = GridMath.BuildGrid(
                Field,
                SizeFt,
                Constants.DEFAULT_SWELL_FACTOR,
                Constants.DEFAULT_COMPACTION,
                Constants.DEFAULT_MAX_DEPTH_MM);
            BalanceResult BalanceResult = Balance.Compute(Grid, "check", Double.PositiveInfinity);
            Int32[,] Counts = new Int32[Grid.Height, Grid.Width];
            foreach (AgdPoint Point in Field.Points)
            {
                (Int32 Bx, Int32 By) Cell = Bin(Grid, Point.Easting, Point.Northing);
                Counts[Cell.By, Cell.Bx] += 1;
            }

            Int32 Occupied = 0;
            Int32 Interpolated = 0;
            Double InterpolatedCut = 0.0;
            Double InterpolatedFill = 0.0;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    if (Counts[By, Bx] > 0)
                    {
                        Occupied += 1;
                        continue;
                    }

                    // A masked cell with no survey point got its elevation from neighbour averaging.
                    Interpolated += 1;
                    (Double Cut, Double Fill) Piece = CellVolume(Grid, Bx, By);
                    InterpolatedCut += Piece.Cut;
                    InterpolatedFill += Piece.Fill;
                }
            }

            Double DesignSq = 0.0;
            Double ExistingSq = 0.0;
            Double DesignMax = 0.0;
            Double ExistingMax = 0.0;
            Int32 Compared = 0;
            Int32 DesignOver10 = 0;
            Int32 DesignOver25 = 0;
            Int32 ExistingOver10 = 0;
            Int32 ExistingOver25 = 0;
            Int32 Outside = 0;
            foreach (AgdPoint Point in Field.Points)
            {
                (Int32 Bx, Int32 By) Cell = Bin(Grid, Point.Easting, Point.Northing);
                if (!Grid.Valid[Cell.By, Cell.Bx])
                {
                    Outside += 1;
                    continue;
                }

                Double DesignMm = (Grid.Target[Cell.By, Cell.Bx] - Point.Proposed) * MM_PER_M;
                Double ExistingMm = (Grid.Existing[Cell.By, Cell.Bx] - Point.Existing) * MM_PER_M;
                Double DesignAbs = Math.Abs(DesignMm);
                Double ExistingAbs = Math.Abs(ExistingMm);
                Compared += 1;
                DesignSq += DesignMm * DesignMm;
                ExistingSq += ExistingMm * ExistingMm;
                if (DesignAbs > DesignMax)
                {
                    DesignMax = DesignAbs;
                }

                if (ExistingAbs > ExistingMax)
                {
                    ExistingMax = ExistingAbs;
                }

                if (DesignAbs > BAND_10_MM)
                {
                    DesignOver10 += 1;
                }

                if (DesignAbs > BAND_25_MM)
                {
                    DesignOver25 += 1;
                }

                if (ExistingAbs > BAND_10_MM)
                {
                    ExistingOver10 += 1;
                }

                if (ExistingAbs > BAND_25_MM)
                {
                    ExistingOver25 += 1;
                }
            }

            return new GridSampleRow
            {
                GridSizeFt = SizeFt,
                Width = Grid.Width,
                Height = Grid.Height,
                ValidCells = CountValid(Grid),
                OccupiedCells = Occupied,
                InterpolatedCells = Interpolated,
                InterpolatedCutBcy = InterpolatedCut,
                InterpolatedFillBcy = InterpolatedFill,
                CutBcy = BalanceResult.TotalSupplyBcy,
                FillBcy = BalanceResult.TotalDemandBcy,
                Imbalance = BalanceResult.RelativeImbalance,
                CutMinusNativeBcy = BalanceResult.TotalSupplyBcy - Native.Cut,
                FillMinusNativeBcy = BalanceResult.TotalDemandBcy - Native.Fill,
                ComparedPoints = Compared,
                PointsOutsideGrid = Outside,
                DesignRmsMm = Compared > 0 ? Math.Sqrt(DesignSq / Compared) : 0.0,
                DesignMaxMm = DesignMax,
                DesignShareOver10Mm = Compared > 0 ? (Double)DesignOver10 / Compared : 0.0,
                DesignShareOver25Mm = Compared > 0 ? (Double)DesignOver25 / Compared : 0.0,
                ExistingRmsMm = Compared > 0 ? Math.Sqrt(ExistingSq / Compared) : 0.0,
                ExistingMaxMm = ExistingMax,
                ExistingShareOver10Mm = Compared > 0 ? (Double)ExistingOver10 / Compared : 0.0,
                ExistingShareOver25Mm = Compared > 0 ? (Double)ExistingOver25 / Compared : 0.0,
                PointAreaM2 = PointArea,
            };
        }

        /// <summary>
        /// Samples the planned elevation at one survey point.
        /// Four valid neighbours use bilinear interpolation. Fewer use inverse distance.
        /// </summary>
        /// <param name="Grid">Grid the predicted rows were snapped to.</param>
        /// <param name="Planned">Planned elevation, same shape as the grid.</param>
        /// <param name="HasPlan">True where a predicted row snapped onto the cell.</param>
        /// <param name="East">Survey easting in metres.</param>
        /// <param name="North">Survey northing in metres.</param>
        /// <returns>The elevation, whether all four corners were present, and whether any sample existed.</returns>
        private static (Double Elevation, Boolean Bilinear, Boolean Found) Interpolate
            (
            Grid Grid,
            Double[,] Planned,
            Boolean[,] HasPlan,
            Double East,
            Double North
            )
        {
            Double Gx = ((East - Grid.MinX) / Grid.GridSizeM) - HALF;
            Double Gy = ((North - Grid.MinY) / Grid.GridSizeM) - HALF;
            Int32 X0 = (Int32)Math.Floor(Gx);
            Int32 Y0 = (Int32)Math.Floor(Gy);
            Double Tx = Gx - X0;
            Double Ty = Gy - Y0;
            Double Weight = 0.0;
            Double Sum = 0.0;
            Int32 Found = 0;
            for (Int32 Dy = 0; Dy <= 1; Dy += 1)
            {
                for (Int32 Dx = 0; Dx <= 1; Dx += 1)
                {
                    Int32 X = X0 + Dx;
                    Int32 Y = Y0 + Dy;
                    if ((X < 0) || (Y < 0) || (X >= Grid.Width) || (Y >= Grid.Height) || !HasPlan[Y, X])
                    {
                        continue;
                    }

                    Double Corner = (Dx == 0 ? (1.0 - Tx) : Tx) * (Dy == 0 ? (1.0 - Ty) : Ty);
                    // A missing corner must not keep a zero bilinear weight, so those points fall through to distance.
                    if (Corner > 0.0)
                    {
                        Sum += Corner * Planned[Y, X];
                        Weight += Corner;
                    }

                    Found += 1;
                }
            }

            if (Found == 4)
            {
                return (Sum, true, true);
            }

            if (Found > 0)
            {
                Double Idw = 0.0;
                Double IdwWeight = 0.0;
                for (Int32 Dy = 0; Dy <= 1; Dy += 1)
                {
                    for (Int32 Dx = 0; Dx <= 1; Dx += 1)
                    {
                        Int32 X = X0 + Dx;
                        Int32 Y = Y0 + Dy;
                        if ((X < 0) || (Y < 0) || (X >= Grid.Width) || (Y >= Grid.Height) || !HasPlan[Y, X])
                        {
                            continue;
                        }

                        Double Dist = Math.Sqrt(((Gx - X) * (Gx - X)) + ((Gy - Y) * (Gy - Y)));
                        Double Inverse = 1.0 / Math.Max(Dist, 1e-6);
                        Idw += Inverse * Planned[Y, X];
                        IdwWeight += Inverse;
                    }
                }

                return (Idw / IdwWeight, false, true);
            }

            (Int32 Bx, Int32 By) Cell = Bin(Grid, East, North);
            if (HasPlan[Cell.By, Cell.Bx])
            {
                return (Planned[Cell.By, Cell.Bx], false, true);
            }

            return (0.0, false, false);
        }

        /// <summary>Reads planned elevations from a predicted AGD. Benchmarks and other codes are skipped.</summary>
        /// <param name="Path">Predicted AGD path.</param>
        /// <param name="Zone">UTM zone of the source field.</param>
        /// <param name="IsNorthern">True when the field is in the northern hemisphere.</param>
        /// <returns>Easting, northing, and planned elevation of each 3GRD row.</returns>
        private static IEnumerable<(Double East, Double North, Double Elevation)> ReadPredicted
            (
            String Path,
            Int32 Zone,
            Boolean IsNorthern
            )
        {
            String[] Lines = File.ReadAllLines(Path);
            for (Int32 Row = 1; Row < Lines.Length; Row += 1)
            {
                String[] Parts = Lines[Row].Split(',');
                if (Parts.Length < 6)
                {
                    continue;
                }

                String Code = Parts[5].Trim();
                if (!String.Equals(Code, "3GRD", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!Double.TryParse(Parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out Double Lat)
                    || !Double.TryParse(Parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out Double Lon)
                    || !Double.TryParse(Parts[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out Double Elevation))
                {
                    continue;
                }

                UtmCoord Utm = Agd.UtmFromLatlon(Lat, Lon);
                // The writer and the reader must use the field's zone. A point that projects elsewhere is not on this grid.
                if ((Utm.Zone != Zone) || (Utm.IsNorthern != IsNorthern))
                {
                    continue;
                }

                yield return (Utm.Easting, Utm.Northing, Elevation);
            }
        }

        /// <summary>Cut supply and fill demand of one valid cell, in BCY.</summary>
        /// <param name="Grid">Grid that owns the cell.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <returns>Supply and demand. Demand includes compaction.</returns>
        private static (Double Cut, Double Fill) CellVolume
            (
            Grid Grid,
            Int32 Bx,
            Int32 By
            )
        {
            Double Delta = Grid.Existing[By, Bx] - Grid.Target[By, Bx];
            if (Delta > 0.0)
            {
                return (Delta * Grid.AreaM2 * Constants.M3_TO_CY, 0.0);
            }

            return (0.0, (-Delta) * Grid.AreaM2 * Constants.M3_TO_CY * Grid.Compaction);
        }

        /// <summary>Cut supply and fill demand of the native points, each given the lattice area.</summary>
        /// <param name="Points">Survey points, including boundary rows the grid also bins.</param>
        /// <param name="AreaM2">Area of one point, in square metres.</param>
        /// <param name="Compaction">Bank cut required per bank yard of fill.</param>
        /// <returns>Supply and demand in BCY.</returns>
        private static (Double Cut, Double Fill) PointVolumes
            (
            List<AgdPoint> Points,
            Double AreaM2,
            Double Compaction
            )
        {
            Double Cut = 0.0;
            Double Fill = 0.0;
            Double Scale = AreaM2 * Constants.M3_TO_CY;
            foreach (AgdPoint Point in Points)
            {
                Double Delta = Point.Existing - Point.Proposed;
                if (Delta > 0.0)
                {
                    Cut += Delta * Scale;
                }
                else if (Delta < 0.0)
                {
                    Fill += (-Delta) * Scale * Compaction;
                }
            }

            return (Cut, Fill);
        }

        /// <summary>
        /// Median nearest-neighbour distance, used as the side of one survey square.
        /// Unique eastings are not the spacing: the lattice is not aligned with UTM axes.
        /// </summary>
        /// <param name="Points">Survey points.</param>
        /// <returns>The same spacing on both axes, in metres.</returns>
        private static (Double EastM, Double NorthM) LatticeSpacing
            (
            List<AgdPoint> Points
            )
        {
            const Double BinM = 2.0;
            Dictionary<(Int32 X, Int32 Y), List<Int32>> Bins = new Dictionary<(Int32 X, Int32 Y), List<Int32>>();
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                (Int32 X, Int32 Y) Key = (
                    (Int32)Math.Floor(Points[Index].Easting / BinM),
                    (Int32)Math.Floor(Points[Index].Northing / BinM));
                if (!Bins.TryGetValue(Key, out List<Int32>? Bucket))
                {
                    Bucket = new List<Int32>();
                    Bins[Key] = Bucket;
                }

                Bucket.Add(Index);
            }

            List<Double> Distances = new List<Double>(Points.Count);
            for (Int32 Index = 0; Index < Points.Count; Index += 1)
            {
                Double Best = Double.PositiveInfinity;
                Int32 Cx = (Int32)Math.Floor(Points[Index].Easting / BinM);
                Int32 Cy = (Int32)Math.Floor(Points[Index].Northing / BinM);
                for (Int32 Oy = -1; Oy <= 1; Oy += 1)
                {
                    for (Int32 Ox = -1; Ox <= 1; Ox += 1)
                    {
                        if (!Bins.TryGetValue((Cx + Ox, Cy + Oy), out List<Int32>? Bucket))
                        {
                            continue;
                        }

                        foreach (Int32 Other in Bucket)
                        {
                            if (Other == Index)
                            {
                                continue;
                            }

                            Double Dx = Points[Index].Easting - Points[Other].Easting;
                            Double Dy = Points[Index].Northing - Points[Other].Northing;
                            Double Dist = (Dx * Dx) + (Dy * Dy);
                            // Ignore a duplicated coordinate. The lattice step is much larger than a millimetre.
                            if ((Dist > 1e-6) && (Dist < Best))
                            {
                                Best = Dist;
                            }
                        }
                    }
                }

                if (Best < Double.PositiveInfinity)
                {
                    Distances.Add(Math.Sqrt(Best));
                }
            }

            Distances.Sort();
            Double Spacing = Distances.Count == 0 ? 0.0 : Distances[Distances.Count / 2];
            return (Spacing, Spacing);
        }

        /// <summary>Counts valid cells.</summary>
        /// <param name="Grid">Built grid.</param>
        /// <returns>The count.</returns>
        private static Int32 CountValid
            (
            Grid Grid
            )
        {
            Int32 Count = 0;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (Grid.Valid[By, Bx])
                    {
                        Count += 1;
                    }
                }
            }

            return Count;
        }

        /// <summary>Same bin index <c>BuildGrid</c> uses, clamped to the array.</summary>
        /// <param name="Grid">Built grid.</param>
        /// <param name="East">Easting in metres.</param>
        /// <param name="North">Northing in metres.</param>
        /// <returns>The cell column and row.</returns>
        private static (Int32 Bx, Int32 By) Bin
            (
            Grid Grid,
            Double East,
            Double North
            )
        {
            Int32 Bx = (Int32)Math.Floor((East - Grid.MinX) / Grid.GridSizeM);
            Int32 By = (Int32)Math.Floor((North - Grid.MinY) / Grid.GridSizeM);
            Bx = Math.Max(0, Math.Min(Grid.Width - 1, Bx));
            By = Math.Max(0, Math.Min(Grid.Height - 1, By));
            return (Bx, By);
        }

        /// <summary>Writes indented JSON.</summary>
        /// <param name="Destination">Destination path. The parent folder is created.</param>
        /// <param name="Body">Object to write.</param>
        private static void WriteJson
            (
            String Destination,
            Object Body
            )
        {
            String? Folder = Path.GetDirectoryName(Path.GetFullPath(Destination));
            if (!String.IsNullOrEmpty(Folder))
            {
                Directory.CreateDirectory(Folder);
            }

            JsonSerializerOptions Options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            };
            File.WriteAllText(Destination, JsonSerializer.Serialize(Body, Options), new UTF8Encoding(false));
        }

        /// <summary>Reads a required flag value.</summary>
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

        /// <summary>Reads an optional flag value.</summary>
        /// <param name="Args">Argument list.</param>
        /// <param name="Flag">Flag including the dashes.</param>
        /// <returns>The value, or null when the flag is absent.</returns>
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

        /// <summary>One grid size in the section-2 table.</summary>
        private sealed class GridSampleRow
        {
            /// <summary>Gets or sets the cell edge in feet.</summary>
            public Double GridSizeFt { get; set; }

            /// <summary>Gets or sets the grid width in cells.</summary>
            public Int32 Width { get; set; }

            /// <summary>Gets or sets the grid height in cells.</summary>
            public Int32 Height { get; set; }

            /// <summary>Gets or sets how many cells the planner treats as field.</summary>
            public Int32 ValidCells { get; set; }

            /// <summary>Gets or sets valid cells that contain at least one survey point.</summary>
            public Int32 OccupiedCells { get; set; }

            /// <summary>Gets or sets valid cells filled by neighbour averaging.</summary>
            public Int32 InterpolatedCells { get; set; }

            /// <summary>Gets or sets cut BCY that sits only on interpolated cells.</summary>
            public Double InterpolatedCutBcy { get; set; }

            /// <summary>Gets or sets fill demand BCY that sits only on interpolated cells.</summary>
            public Double InterpolatedFillBcy { get; set; }

            /// <summary>Gets or sets gridded cut supply in BCY.</summary>
            public Double CutBcy { get; set; }

            /// <summary>Gets or sets gridded fill demand in BCY.</summary>
            public Double FillBcy { get; set; }

            /// <summary>Gets or sets relative imbalance, |cut-fill| / max(cut, fill).</summary>
            public Double Imbalance { get; set; }

            /// <summary>Gets or sets gridded cut minus native cut, in BCY.</summary>
            public Double CutMinusNativeBcy { get; set; }

            /// <summary>Gets or sets gridded fill demand minus native fill demand, in BCY.</summary>
            public Double FillMinusNativeBcy { get; set; }

            /// <summary>Gets or sets survey points that landed in a valid cell.</summary>
            public Int32 ComparedPoints { get; set; }

            /// <summary>Gets or sets survey points that landed outside the valid mask.</summary>
            public Int32 PointsOutsideGrid { get; set; }

            /// <summary>Gets or sets RMS of cell design minus the 2 ft design, in millimetres.</summary>
            public Double DesignRmsMm { get; set; }

            /// <summary>Gets or sets the largest absolute design miss, in millimetres.</summary>
            public Double DesignMaxMm { get; set; }

            /// <summary>Gets or sets the share of compared points more than 10 mm off the cell design.</summary>
            public Double DesignShareOver10Mm { get; set; }

            /// <summary>Gets or sets the share of compared points more than 25 mm off the cell design.</summary>
            public Double DesignShareOver25Mm { get; set; }

            /// <summary>Gets or sets RMS of cell existing minus the 2 ft existing, in millimetres.</summary>
            public Double ExistingRmsMm { get; set; }

            /// <summary>Gets or sets the largest absolute existing miss, in millimetres.</summary>
            public Double ExistingMaxMm { get; set; }

            /// <summary>Gets or sets the share of compared points more than 10 mm off the cell ground.</summary>
            public Double ExistingShareOver10Mm { get; set; }

            /// <summary>Gets or sets the share of compared points more than 25 mm off the cell ground.</summary>
            public Double ExistingShareOver25Mm { get; set; }

            /// <summary>Gets or sets the area given to each native point, in square metres.</summary>
            public Double PointAreaM2 { get; set; }
        }

        /// <summary>Section-2 file: the native reference plus one row per grid size.</summary>
        private sealed class GridSampleFile
        {
            /// <summary>Gets or sets the survey path.</summary>
            public String AgdPath { get; set; } = String.Empty;

            /// <summary>Gets or sets how many survey points were binned.</summary>
            public Int32 Points { get; set; }

            /// <summary>Gets or sets the median east spacing in feet.</summary>
            public Double EastSpacingFt { get; set; }

            /// <summary>Gets or sets the median north spacing in feet.</summary>
            public Double NorthSpacingFt { get; set; }

            /// <summary>Gets or sets the area of one native point, in square metres.</summary>
            public Double PointAreaM2 { get; set; }

            /// <summary>Gets or sets the compaction used for fill demand.</summary>
            public Double Compaction { get; set; }

            /// <summary>Gets or sets native cut supply in BCY.</summary>
            public Double NativeCutBcy { get; set; }

            /// <summary>Gets or sets native fill demand in BCY.</summary>
            public Double NativeFillBcy { get; set; }

            /// <summary>Gets or sets native relative imbalance.</summary>
            public Double NativeImbalance { get; set; }

            /// <summary>Gets or sets one row per grid size.</summary>
            public List<GridSampleRow> Rows { get; set; } = new List<GridSampleRow>();
        }

        /// <summary>Section-3 end-surface comparison at the native points.</summary>
        private sealed class SurveyRow
        {
            /// <summary>Gets or sets the haul grid size in feet.</summary>
            public Double GridSizeFt { get; set; }

            /// <summary>Gets or sets how many 3GRD rows were read.</summary>
            public Int32 PredictedRows { get; set; }

            /// <summary>Gets or sets predicted rows that did not snap to a cell centre.</summary>
            public Int32 UnsnappedRows { get; set; }

            /// <summary>Gets or sets native points that received a planned elevation.</summary>
            public Int32 ComparedPoints { get; set; }

            /// <summary>Gets or sets native points with no planned sample nearby.</summary>
            public Int32 MissingPoints { get; set; }

            /// <summary>Gets or sets points interpolated from four cell centres.</summary>
            public Int32 BilinearPoints { get; set; }

            /// <summary>Gets or sets points that used inverse distance or the containing cell.</summary>
            public Int32 FallbackPoints { get; set; }

            /// <summary>Gets or sets RMS of planned elevation minus the 2 ft design, in millimetres.</summary>
            public Double RmsMm { get; set; }

            /// <summary>Gets or sets the largest absolute miss, in millimetres.</summary>
            public Double MaxMm { get; set; }

            /// <summary>Gets or sets the share of compared points more than 10 mm off the design.</summary>
            public Double ShareOver10Mm { get; set; }

            /// <summary>Gets or sets the share of compared points more than 25 mm off the design.</summary>
            public Double ShareOver25Mm { get; set; }

            /// <summary>Gets or sets how many compared points are more than 10 mm off.</summary>
            public Int32 PointsOver10Mm { get; set; }

            /// <summary>Gets or sets how many compared points are more than 25 mm off.</summary>
            public Int32 PointsOver25Mm { get; set; }

            /// <summary>Gets or sets bank volume of points more than 10 mm off, in BCY.</summary>
            public Double ResidueBcy { get; set; }

            /// <summary>Gets or sets bank volume of the absolute miss at every compared point, in BCY.</summary>
            public Double AllErrorBcy { get; set; }

            /// <summary>Gets or sets the area given to each native point, in square metres.</summary>
            public Double PointAreaM2 { get; set; }
        }
    }
}

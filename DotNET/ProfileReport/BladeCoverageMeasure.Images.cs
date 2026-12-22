using System.Globalization;

using HaulBuilder;

using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace ProfileReport
{
    /// <summary>
    /// PNG figures for the blade-coverage measurement.
    /// The pictures are drawn from lanes the planner already published.
    /// </summary>
    internal static partial class BladeCoverageMeasure
    {
        /// <summary>Colour scale for the surface maps, in millimetres. Darker means past this.</summary>
        private const Double SURFACE_SCALE_MM = 50.0;

        /// <summary>Colour scale for depth the plan records and the blade misses, in millimetres.</summary>
        private const Double MISSED_SCALE_MM = 120.0;

        /// <summary>
        /// Writes the figures for one field, and the volume chart when both reports exist.
        /// </summary>
        /// <param name="Field">Survey points.</param>
        /// <param name="Grid">Haul grid.</param>
        /// <param name="Lanes">Published blade-down lanes.</param>
        /// <param name="Hits">Sweep hits, one list per cell.</param>
        /// <param name="Half">Blade half-width in metres.</param>
        /// <param name="ImageDir">Output folder.</param>
        /// <param name="FieldName">area-c-finish or shop2-finish.</param>
        /// <param name="ReportDir">Folder that holds blade-coverage.txt for this field.</param>
        private static void DrawPictures
            (
            AgdField Field,
            Grid Grid,
            List<Lane> Lanes,
            List<Hit>[] Hits,
            Double Half,
            String ImageDir,
            String FieldName,
            String ReportDir
            )
        {
            Directory.CreateDirectory(ImageDir);
            List<Sample> Samples = CollectSamples(Field, Grid, Lanes, Hits, Half);
            if (String.Equals(FieldName, "area-c-finish", StringComparison.OrdinalIgnoreCase))
            {
                DrawLaneTrio(Grid, Lanes, Hits, Half, ImageDir);
                DrawCurvedLane(Grid, Lanes, Hits, Half, ImageDir);
            }

            if (String.Equals(FieldName, "shop2-finish", StringComparison.OrdinalIgnoreCase))
            {
                DrawMissed(Grid, Samples, ImageDir);
            }

            DrawSurface(Samples, ImageDir, FieldName, TitleOf(FieldName));
            DrawVolumeChart(ImageDir, ReportDir);
            Console.WriteLine("Pictures are in " + Path.GetFullPath(ImageDir));
        }

        /// <summary>One 2 ft point and the elevation misses used by the maps.</summary>
        private struct Sample
        {
            /// <summary>Easting, metres.</summary>
            public Double X;

            /// <summary>Northing, metres.</summary>
            public Double Y;

            /// <summary>Published plan minus the blade, millimetres. NaN when neither moved soil.</summary>
            public Double PlanMm;

            /// <summary>50% rule minus the blade, millimetres. NaN when neither moved soil.</summary>
            public Double BestMm;

            /// <summary>Depth the plan records at a point no blade covers, millimetres. Zero when the blade covers it or the plan does not.</summary>
            public Double LeftMm;
        }

        /// <summary>Walks the survey once and keeps the numbers the maps draw.</summary>
        /// <param name="Field">Survey.</param>
        /// <param name="Grid">Haul grid.</param>
        /// <param name="Lanes">Lanes.</param>
        /// <param name="Hits">Hits.</param>
        /// <param name="Half">Blade half-width.</param>
        /// <returns>One sample per point inside the grid.</returns>
        private static List<Sample> CollectSamples
            (
            AgdField Field,
            Grid Grid,
            List<Lane> Lanes,
            List<Hit>[] Hits,
            Double Half
            )
        {
            List<Sample> Samples = new List<Sample>(Field.Points.Count);
            Int32 PlanRule = Thresholds.Length;
            Int32 FractionRule = Thresholds.Length + 1;
            Int32 AwareRule = Thresholds.Length + 2;
            Int32 BestRule = -1;
            for (Int32 Rule = 0; Rule < Thresholds.Length; Rule += 1)
            {
                if (Math.Abs(Thresholds[Rule] - 0.50) < 0.001)
                {
                    BestRule = Rule;
                }
            }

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

                List<Hit>? List = Hits[(By * Grid.Width) + Bx];
                Double PlanCut = 0.0;
                Double PlanFill = 0.0;
                Double BestCut = 0.0;
                Double BestFill = 0.0;
                Double PhysCut = 0.0;
                Double PhysFill = 0.0;
                Double Left = 0.0;
                Boolean UnderAny = false;
                if (List != null)
                {
                    for (Int32 Index = 0; Index < List.Count; Index += 1)
                    {
                        Hit Hit = List[Index];
                        Boolean Under = (Hit.Fraction >= 0.999)
                            || ((Hit.Fraction > 0.0) && Covered(Lanes[Hit.Lane], Point.Easting, Point.Northing, Half));
                        if (Under)
                        {
                            UnderAny = true;
                            if (Hit.Cut)
                            {
                                PhysCut += Hit.DepthM;
                            }
                            else
                            {
                                PhysFill += Hit.DepthM;
                            }
                        }

                        Double PlanDepth = RuleDepth(PlanRule, Hit, PlanRule, FractionRule, AwareRule, null);
                        Double BestDepth = (BestRule >= 0)
                            ? RuleDepth(BestRule, Hit, PlanRule, FractionRule, AwareRule, null)
                            : 0.0;
                        if (Hit.Cut)
                        {
                            PlanCut += PlanDepth;
                            BestCut += BestDepth;
                        }
                        else
                        {
                            PlanFill += PlanDepth;
                            BestFill += BestDepth;
                        }

                        // Credited depth at a point the blade misses is work the books finished and the steel did not.
                        if (Hit.Credited && !Under)
                        {
                            Left += Hit.DepthM;
                        }
                    }
                }

                // A later hit on the same point can cover it. Drop the leftover if any blade reached it.
                if (UnderAny)
                {
                    Left = 0.0;
                }

                Boolean PlanTouched = (PlanCut > 0.0) || (PlanFill > 0.0) || (PhysCut > 0.0) || (PhysFill > 0.0);
                Boolean BestTouched = (BestCut > 0.0) || (BestFill > 0.0) || (PhysCut > 0.0) || (PhysFill > 0.0);
                Sample Sample = new Sample
                {
                    X = Point.Easting,
                    Y = Point.Northing,
                    PlanMm = PlanTouched ? ((PhysCut - PlanCut) - (PhysFill - PlanFill)) * 1000.0 : Double.NaN,
                    BestMm = BestTouched ? ((PhysCut - BestCut) - (PhysFill - BestFill)) * 1000.0 : Double.NaN,
                    LeftMm = Left * 1000.0,
                };
                Samples.Add(Sample);
            }

            return Samples;
        }

        /// <summary>Plain title for a field slug.</summary>
        /// <param name="FieldName">Slug.</param>
        /// <returns>Words for the picture.</returns>
        private static String TitleOf
            (
            String FieldName
            )
        {
            if (String.Equals(FieldName, "shop2-finish", StringComparison.OrdinalIgnoreCase))
            {
                return "Shop 2 Finish";
            }

            if (String.Equals(FieldName, "area-c-finish", StringComparison.OrdinalIgnoreCase))
            {
                return "Area C Finish";
            }

            return FieldName;
        }

        /// <summary>Three published lanes: near an axis, on a diagonal, and around a bend.</summary>
        /// <param name="Grid">Grid.</param>
        /// <param name="Lanes">Lanes.</param>
        /// <param name="Hits">Hits.</param>
        /// <param name="Half">Blade half-width.</param>
        /// <param name="ImageDir">Output folder.</param>
        private static void DrawLaneTrio
            (
            Grid Grid,
            List<Lane> Lanes,
            List<Hit>[] Hits,
            Double Half,
            String ImageDir
            )
        {
            Int32 Axis = PickLane(Lanes, LaneKind.Axis);
            Int32 Diagonal = PickLane(Lanes, LaneKind.Diagonal);
            Int32 Curve = PickLane(Lanes, LaneKind.Curve);
            if ((Axis < 0) || (Diagonal < 0) || (Curve < 0))
            {
                Console.WriteLine("Lane picture skipped. A straight, diagonal, or curved lane was missing.");
                return;
            }

            const Int32 PanelW = 460;
            const Int32 PanelH = 420;
            const Int32 Gap = 16;
            const Int32 Top = 112;
            const Int32 Legend = 118;
            Int32 Width = (PanelW * 3) + (Gap * 4);
            Int32 Height = Top + PanelH + Legend;
            using Image<Rgba32> Image = new Image<Rgba32>(Width, Height, new Rgba32(255, 255, 255, 255));
            DrawText(Image, Gap, 10, "AREA C FINISH. THREE REAL LANES.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 36, "BLUE IS THE SHARE OF THE CELL THE BLADE SWEEPS.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 62, "RED LINES ARE THE BLADE EDGES.", new Rgba32(20, 20, 20, 255), 2);
            String[] Captions =
            {
                "Near an axis",
                "On a diagonal",
                "Around a bend",
            };
            Int32[] Ids = { Axis, Diagonal, Curve };
            for (Int32 Panel = 0; Panel < 3; Panel += 1)
            {
                Int32 Left = Gap + (Panel * (PanelW + Gap));
                DrawText(Image, Left, Top - 22, Captions[Panel], new Rgba32(20, 20, 20, 255), 2);
                DrawLanePanel(Image, Grid, Lanes, Hits, Half, Ids[Panel], Left, Top, PanelW, PanelH, false);
            }

            DrawOutlineLegend(Image, Gap, Top + PanelH + 16);
            Image.SaveAsPng(Path.Combine(ImageDir, "area-c-finish-lanes.png"));
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Lane picture uses lanes {0}, {1}, {2}.",
                Axis,
                Diagonal,
                Curve));
        }

        /// <summary>One curved lane, with the threshold outlines and with the fractional paint.</summary>
        /// <param name="Grid">Grid.</param>
        /// <param name="Lanes">Lanes.</param>
        /// <param name="Hits">Hits.</param>
        /// <param name="Half">Blade half-width.</param>
        /// <param name="ImageDir">Output folder.</param>
        private static void DrawCurvedLane
            (
            Grid Grid,
            List<Lane> Lanes,
            List<Hit>[] Hits,
            Double Half,
            String ImageDir
            )
        {
            Int32 Curve = PickLane(Lanes, LaneKind.Curve);
            if (Curve < 0)
            {
                return;
            }

            const Int32 PanelW = 520;
            const Int32 PanelH = 460;
            const Int32 Gap = 18;
            const Int32 Top = 118;
            Int32 Width = (PanelW * 2) + (Gap * 3);
            Int32 Height = Top + PanelH + 24;
            using Image<Rgba32> Image = new Image<Rgba32>(Width, Height, new Rgba32(255, 255, 255, 255));
            DrawText(Image, Gap, 10, "ONE REAL BEND ON AREA C FINISH.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 36, "LEFT: WHOLE CELLS THE RULES TAKE.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 62, "RIGHT: DEPTH TIMES THE SWEPT SHARE.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, Top - 22, "23, 30, AND 50 PERCENT", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap + PanelW + Gap, Top - 22, "FRACTIONAL RULE", new Rgba32(20, 20, 20, 255), 2);
            DrawLanePanel(Image, Grid, Lanes, Hits, Half, Curve, Gap, Top, PanelW, PanelH, false);
            DrawLanePanel(Image, Grid, Lanes, Hits, Half, Curve, Gap + PanelW + Gap, Top, PanelW, PanelH, true);
            Image.SaveAsPng(Path.Combine(ImageDir, "area-c-finish-curve.png"));
        }

        /// <summary>Which lane the trio wants.</summary>
        private enum LaneKind
        {
            /// <summary>Folded heading near 0 degrees and mostly straight.</summary>
            Axis = 0,

            /// <summary>Folded heading near 45 degrees.</summary>
            Diagonal = 1,

            /// <summary>A visible bend, not the minimum-radius kink of a few metres.</summary>
            Curve = 2,
        }

        /// <summary>Picks one lane of the asked kind. Longer clear examples win.</summary>
        /// <param name="Lanes">Lanes.</param>
        /// <param name="Kind">Kind.</param>
        /// <returns>Lane index, or -1.</returns>
        private static Int32 PickLane
            (
            List<Lane> Lanes,
            LaneKind Kind
            )
        {
            Int32 Best = -1;
            Double BestScore = 0.0;
            for (Int32 Index = 0; Index < Lanes.Count; Index += 1)
            {
                Lane Lane = Lanes[Index];
                if (Lane.Grade || (Lane.LengthM < 18.0) || (Lane.LengthM > 70.0))
                {
                    continue;
                }

                Double Axis = Lane.HeadingBins[0] / Lane.LengthM;
                Double Diagonal = (Lane.HeadingBins[6] + Lane.HeadingBins[7] + Lane.HeadingBins[8]) / Lane.LengthM;
                Double Bend = (Lane.CurveBins[1] + Lane.CurveBins[2]) / Lane.LengthM;
                Double Straight = Lane.CurveBins[5] / Lane.LengthM;
                Double Score = 0.0;
                if (Kind == LaneKind.Axis)
                {
                    // A lane that stays near an axis, so the picture is not a diagonal in disguise.
                    if ((Axis < 0.55) || (Straight < 0.45))
                    {
                        continue;
                    }

                    Score = Axis * Lane.LengthM;
                }
                else if (Kind == LaneKind.Diagonal)
                {
                    if (Diagonal < 0.5)
                    {
                        continue;
                    }

                    Score = Diagonal * Lane.LengthM;
                }
                else
                {
                    // 8–30 m radius is a bend the eye can see. The 6.86 m minimum is almost unused.
                    if (Bend < 0.35)
                    {
                        continue;
                    }

                    Score = Bend * Lane.LengthM;
                }

                if (Score > BestScore)
                {
                    BestScore = Score;
                    Best = Index;
                }
            }

            return Best;
        }

        /// <summary>Draws one lane into a panel. North is up.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="Grid">Grid.</param>
        /// <param name="Lanes">Lanes.</param>
        /// <param name="Hits">Hits.</param>
        /// <param name="Half">Blade half-width.</param>
        /// <param name="LaneIndex">Lane.</param>
        /// <param name="Left">Panel left.</param>
        /// <param name="Top">Panel top.</param>
        /// <param name="PanelW">Panel width.</param>
        /// <param name="PanelH">Panel height.</param>
        /// <param name="Fractional">True paints the share and skips the threshold outlines.</param>
        private static void DrawLanePanel
            (
            Image<Rgba32> Image,
            Grid Grid,
            List<Lane> Lanes,
            List<Hit>[] Hits,
            Double Half,
            Int32 LaneIndex,
            Int32 Left,
            Int32 Top,
            Int32 PanelW,
            Int32 PanelH,
            Boolean Fractional
            )
        {
            Lane Lane = Lanes[LaneIndex];
            List<(Int32 Bx, Int32 By, Double Fraction)> Cells = LaneCells(Hits, Grid, LaneIndex);
            if (Cells.Count == 0)
            {
                return;
            }

            (Int32 Bx, Int32 By) Focus = FocusCell(Lane, Grid);
            Int32 X0 = Focus.Bx;
            Int32 X1 = Focus.Bx;
            Int32 Y0 = Focus.By;
            Int32 Y1 = Focus.By;
            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                if (Math.Abs(Cells[Index].Bx - Focus.Bx) > 8)
                {
                    continue;
                }

                if (Math.Abs(Cells[Index].By - Focus.By) > 8)
                {
                    continue;
                }

                if (Cells[Index].Bx < X0) X0 = Cells[Index].Bx;
                if (Cells[Index].Bx > X1) X1 = Cells[Index].Bx;
                if (Cells[Index].By < Y0) Y0 = Cells[Index].By;
                if (Cells[Index].By > Y1) Y1 = Cells[Index].By;
            }

            X0 -= 1;
            Y0 -= 1;
            X1 += 1;
            Y1 += 1;
            Double WorldW = (X1 - X0 + 1) * Grid.GridSizeM;
            Double WorldH = (Y1 - Y0 + 1) * Grid.GridSizeM;
            Double PxPerM = Math.Min((PanelW - 8) / WorldW, (PanelH - 8) / WorldH);
            Int32 DrawW = (Int32)Math.Round(WorldW * PxPerM);
            Int32 DrawH = (Int32)Math.Round(WorldH * PxPerM);
            Int32 Ox = Left + ((PanelW - DrawW) / 2);
            Int32 Oy = Top + ((PanelH - DrawH) / 2);
            FillRect(Image, Left, Top, PanelW, PanelH, new Rgba32(248, 248, 248, 255));
            Double MinX = Grid.MinX + (X0 * Grid.GridSizeM);
            Double MinY = Grid.MinY + (Y0 * Grid.GridSizeM);

            for (Int32 By = Y0; By <= Y1; By += 1)
            {
                for (Int32 Bx = X0; Bx <= X1; Bx += 1)
                {
                    if ((Bx < 0) || (By < 0) || (Bx >= Grid.Width) || (By >= Grid.Height) || !Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    (Int32 Px, Int32 Py, Int32 Pw, Int32 Ph) Rect = CellRect(Grid, Bx, By, MinX, MinY, Ox, Oy, DrawH, PxPerM);
                    FillRect(Image, Rect.Px, Rect.Py, Rect.Pw, Rect.Ph, new Rgba32(255, 255, 255, 255));
                    StrokeRect(Image, Rect.Px, Rect.Py, Rect.Pw, Rect.Ph, new Rgba32(220, 220, 220, 255));
                }
            }

            for (Int32 Index = 0; Index < Cells.Count; Index += 1)
            {
                (Int32 Bx, Int32 By, Double Fraction) Cell = Cells[Index];
                if ((Cell.Bx < X0) || (Cell.Bx > X1) || (Cell.By < Y0) || (Cell.By > Y1))
                {
                    continue;
                }

                (Int32 Px, Int32 Py, Int32 Pw, Int32 Ph) Rect = CellRect(Grid, Cell.Bx, Cell.By, MinX, MinY, Ox, Oy, DrawH, PxPerM);
                FillRect(Image, Rect.Px + 1, Rect.Py + 1, Math.Max(1, Rect.Pw - 2), Math.Max(1, Rect.Ph - 2), FractionBlue(Cell.Fraction));
                if (!Fractional)
                {
                    // Outer ring is the live 23% test. Inner rings are 30% and 50%.
                    if (Cell.Fraction >= 0.23)
                    {
                        StrokeRect(Image, Rect.Px + 1, Rect.Py + 1, Rect.Pw - 2, Rect.Ph - 2, new Rgba32(224, 122, 0, 255));
                    }

                    if (Cell.Fraction >= 0.30)
                    {
                        StrokeRect(Image, Rect.Px + 3, Rect.Py + 3, Rect.Pw - 6, Rect.Ph - 6, new Rgba32(27, 127, 58, 255));
                    }

                    if (Cell.Fraction >= 0.50)
                    {
                        StrokeRect(Image, Rect.Px + 5, Rect.Py + 5, Rect.Pw - 10, Rect.Ph - 10, new Rgba32(0, 0, 0, 255));
                    }
                }
            }

            DrawBladeEdges(Image, Lane, Half, MinX, MinY, Ox, Oy, DrawW, DrawH, PxPerM);
        }

        /// <summary>Cells this lane sweeps or is credited with.</summary>
        /// <param name="Hits">Hits.</param>
        /// <param name="Grid">Grid. Width selects the slot.</param>
        /// <param name="LaneIndex">Lane.</param>
        /// <returns>Cells.</returns>
        private static List<(Int32 Bx, Int32 By, Double Fraction)> LaneCells
            (
            List<Hit>[] Hits,
            Grid Grid,
            Int32 LaneIndex
            )
        {
            List<(Int32 Bx, Int32 By, Double Fraction)> Cells = new List<(Int32, Int32, Double)>();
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
                    if ((Hit.Lane == LaneIndex) && ((Hit.Fraction > 0.02) || Hit.Credited))
                    {
                        Cells.Add((Hit.Bx, Hit.By, Hit.Fraction));
                    }
                }
            }

            _ = Grid.Width;
            return Cells;
        }

        /// <summary>Cell nearest the middle of the lane, so a long lane is cropped on its own ground.</summary>
        /// <param name="Lane">Lane.</param>
        /// <param name="Grid">Grid.</param>
        /// <returns>Cell column and row.</returns>
        private static (Int32 Bx, Int32 By) FocusCell
            (
            Lane Lane,
            Grid Grid
            )
        {
            Int32 Mid = Lane.X.Length / 2;
            Int32 Bx = (Int32)Math.Floor((Lane.X[Mid] - Grid.MinX) / Grid.GridSizeM);
            Int32 By = (Int32)Math.Floor((Lane.Y[Mid] - Grid.MinY) / Grid.GridSizeM);
            return (Bx, By);
        }

        /// <summary>Pixel rectangle of one cell. North is up.</summary>
        /// <param name="Grid">Grid.</param>
        /// <param name="Bx">Column.</param>
        /// <param name="By">Row.</param>
        /// <param name="MinX">West edge of the window.</param>
        /// <param name="MinY">South edge of the window.</param>
        /// <param name="Ox">Pixel origin x.</param>
        /// <param name="Oy">Pixel origin y of the window's north edge is Oy, south is Oy+DrawH.</param>
        /// <param name="DrawH">Window height in pixels.</param>
        /// <param name="PxPerM">Scale.</param>
        /// <returns>Left, top, width, height.</returns>
        private static (Int32 Px, Int32 Py, Int32 Pw, Int32 Ph) CellRect
            (
            Grid Grid,
            Int32 Bx,
            Int32 By,
            Double MinX,
            Double MinY,
            Int32 Ox,
            Int32 Oy,
            Int32 DrawH,
            Double PxPerM
            )
        {
            Double X = Grid.MinX + (Bx * Grid.GridSizeM);
            Double Y = Grid.MinY + (By * Grid.GridSizeM);
            Int32 Left = Ox + (Int32)Math.Round((X - MinX) * PxPerM);
            Int32 Right = Ox + (Int32)Math.Round((X + Grid.GridSizeM - MinX) * PxPerM);
            Int32 South = Oy + DrawH - (Int32)Math.Round((Y - MinY) * PxPerM);
            Int32 North = Oy + DrawH - (Int32)Math.Round((Y + Grid.GridSizeM - MinY) * PxPerM);
            return (Left, North, Math.Max(1, Right - Left), Math.Max(1, South - North));
        }

        /// <summary>Paints the blade edges in red inside the window.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="Lane">Lane.</param>
        /// <param name="Half">Half-width.</param>
        /// <param name="MinX">Window west.</param>
        /// <param name="MinY">Window south.</param>
        /// <param name="Ox">Pixel x of the window west.</param>
        /// <param name="Oy">Pixel y of the window north.</param>
        /// <param name="DrawW">Window width.</param>
        /// <param name="DrawH">Window height.</param>
        /// <param name="PxPerM">Scale.</param>
        private static void DrawBladeEdges
            (
            Image<Rgba32> Image,
            Lane Lane,
            Double Half,
            Double MinX,
            Double MinY,
            Int32 Ox,
            Int32 Oy,
            Int32 DrawW,
            Int32 DrawH,
            Double PxPerM
            )
        {
            Rgba32 Red = new Rgba32(198, 40, 40, 255);
            Int32 Step = Math.Max(1, (Int32)(1.5 / PxPerM));
            for (Int32 Py = 0; Py < DrawH; Py += Step)
            {
                for (Int32 Px = 0; Px < DrawW; Px += Step)
                {
                    Double X = MinX + (Px / PxPerM);
                    Double Y = MinY + ((DrawH - Py) / PxPerM);
                    if (!Covered(Lane, X, Y, Half))
                    {
                        continue;
                    }

                    Boolean Edge = !Covered(Lane, X + (Step / PxPerM), Y, Half)
                        || !Covered(Lane, X - (Step / PxPerM), Y, Half)
                        || !Covered(Lane, X, Y + (Step / PxPerM), Half)
                        || !Covered(Lane, X, Y - (Step / PxPerM), Half);
                    if (Edge)
                    {
                        FillRect(Image, Ox + Px, Oy + Py, Step, Step, Red);
                    }
                }
            }
        }

        /// <summary>Blue for a swept share. White is none, deep blue is the whole cell.</summary>
        /// <param name="Fraction">Share from 0 to 1.</param>
        /// <returns>Colour.</returns>
        private static Rgba32 FractionBlue
            (
            Double Fraction
            )
        {
            Double T = Fraction < 0.0 ? 0.0 : (Fraction > 1.0 ? 1.0 : Fraction);
            Byte R = (Byte)(255 - (Int32)(244 * T));
            Byte G = (Byte)(255 - (Int32)(194 * T));
            Byte B = (Byte)(255 - (Int32)(110 * T));
            return new Rgba32(R, G, B, 255);
        }

        /// <summary>Legend under the three-lane picture.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        private static void DrawOutlineLegend
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y
            )
        {
            DrawSwatch(Image, X, Y, FractionBlue(0.0), FractionBlue(1.0), "NONE SWEPT TO THE WHOLE CELL");
            DrawBoxKey(Image, X, Y + 36, new Rgba32(224, 122, 0, 255), "OUTER BOX: CURRENT RULE, 23 PERCENT");
            DrawBoxKey(Image, X + 520, Y + 36, new Rgba32(27, 127, 58, 255), "MIDDLE BOX: 30 PERCENT");
            DrawBoxKey(Image, X + 980, Y + 36, new Rgba32(0, 0, 0, 255), "INNER BOX: 50 PERCENT");
        }

        /// <summary>A horizontal colour bar and a caption.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        /// <param name="From">Colour at the left.</param>
        /// <param name="To">Colour at the right.</param>
        /// <param name="Caption">Words.</param>
        private static void DrawSwatch
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y,
            Rgba32 From,
            Rgba32 To,
            String Caption
            )
        {
            for (Int32 Index = 0; Index < 180; Index += 1)
            {
                Double T = Index / 179.0;
                Rgba32 Color = new Rgba32(
                    (Byte)(From.R + ((To.R - From.R) * T)),
                    (Byte)(From.G + ((To.G - From.G) * T)),
                    (Byte)(From.B + ((To.B - From.B) * T)),
                    255);
                FillRect(Image, X + Index, Y, 1, 14, Color);
            }

            DrawText(Image, X + 190, Y, Caption, new Rgba32(20, 20, 20, 255), 2);
        }

        /// <summary>A small outlined square and a caption.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        /// <param name="Color">Outline.</param>
        /// <param name="Caption">Words.</param>
        private static void DrawBoxKey
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y,
            Rgba32 Color,
            String Caption
            )
        {
            StrokeRect(Image, X, Y, 16, 16, Color);
            StrokeRect(Image, X + 1, Y + 1, 14, 14, Color);
            DrawText(Image, X + 24, Y, Caption, new Rgba32(20, 20, 20, 255), 2);
        }

        /// <summary>Side-by-side maps of simulated ground minus the blade.</summary>
        /// <param name="Samples">Points.</param>
        /// <param name="ImageDir">Output folder.</param>
        /// <param name="FieldName">Slug for the file name.</param>
        /// <param name="Title">Field words.</param>
        private static void DrawSurface
            (
            List<Sample> Samples,
            String ImageDir,
            String FieldName,
            String Title
            )
        {
            if (Samples.Count == 0)
            {
                return;
            }

            const Int32 PanelW = 620;
            const Int32 PanelH = 620;
            const Int32 Gap = 24;
            const Int32 Top = 118;
            Int32 Width = (PanelW * 2) + (Gap * 3) + 150;
            Int32 Height = Top + PanelH + 20;
            using Image<Rgba32> Image = new Image<Rgba32>(Width, Height, new Rgba32(255, 255, 255, 255));
            DrawText(Image, Gap, 10, Title + ". SIMULATED GROUND MINUS THE BLADE.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 36, "RED: THE RULE LEAVES THE GROUND HIGHER.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 62, "BLUE: THE RULE LEAVES THE GROUND LOWER.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, Top - 22, "PUBLISHED PLAN", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap + PanelW + Gap, Top - 22, "50 PERCENT RULE", new Rgba32(20, 20, 20, 255), 2);
            (Double MinX, Double MinY, Double MaxX, Double MaxY) Box = Bounds(Samples);
            PaintSurface(Image, Samples, Box, Gap, Top, PanelW, PanelH, true);
            PaintSurface(Image, Samples, Box, Gap + PanelW + Gap, Top, PanelW, PanelH, false);
            DrawDivergeBar(Image, Gap + (PanelW * 2) + (Gap * 2), Top + 80);
            Image.SaveAsPng(Path.Combine(ImageDir, FieldName + "-surface.png"));
        }

        /// <summary>Paints one surface panel.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="Samples">Points.</param>
        /// <param name="Box">Field bounds.</param>
        /// <param name="Left">Panel left.</param>
        /// <param name="Top">Panel top.</param>
        /// <param name="PanelW">Width.</param>
        /// <param name="PanelH">Height.</param>
        /// <param name="Plan">True uses the published plan. False uses 50%.</param>
        private static void PaintSurface
            (
            Image<Rgba32> Image,
            List<Sample> Samples,
            (Double MinX, Double MinY, Double MaxX, Double MaxY) Box,
            Int32 Left,
            Int32 Top,
            Int32 PanelW,
            Int32 PanelH,
            Boolean Plan
            )
        {
            FillRect(Image, Left, Top, PanelW, PanelH, new Rgba32(245, 245, 245, 255));
            Double PxPerM = Math.Min(PanelW / Math.Max(1.0, Box.MaxX - Box.MinX), PanelH / Math.Max(1.0, Box.MaxY - Box.MinY));
            Int32 Dot = PxPerM > 3.0 ? 2 : 1;
            Rgba32 Grey = new Rgba32(210, 210, 210, 255);
            for (Int32 Index = 0; Index < Samples.Count; Index += 1)
            {
                Sample Sample = Samples[Index];
                Int32 Px = Left + (Int32)((Sample.X - Box.MinX) * PxPerM);
                Int32 Py = Top + PanelH - (Int32)((Sample.Y - Box.MinY) * PxPerM);
                Double Mm = Plan ? Sample.PlanMm : Sample.BestMm;
                Rgba32 Color = Double.IsNaN(Mm) ? Grey : Diverge(Mm / SURFACE_SCALE_MM);
                FillRect(Image, Px, Py, Dot, Dot, Color);
            }
        }

        /// <summary>Shop 2 points the plan finishes and no blade reaches, plus a zoom.</summary>
        /// <param name="Grid">Grid. Kept so the picture stays tied to the haul cells.</param>
        /// <param name="Samples">Points.</param>
        /// <param name="ImageDir">Output folder.</param>
        private static void DrawMissed
            (
            Grid Grid,
            List<Sample> Samples,
            String ImageDir
            )
        {
            _ = Grid.Width;
            const Int32 PanelW = 680;
            const Int32 PanelH = 680;
            const Int32 Gap = 20;
            const Int32 Top = 118;
            Int32 Width = (PanelW * 2) + (Gap * 3) + 140;
            Int32 Height = Top + PanelH + 16;
            using Image<Rgba32> Image = new Image<Rgba32>(Width, Height, new Rgba32(255, 255, 255, 255));
            DrawText(Image, Gap, 10, "SHOP 2 FINISH. PLAN SAYS THESE POINTS ARE DONE.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 36, "NO BLADE SWEEPS THEM. COLOUR IS THE DEPTH LEFT BEHIND.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap, 62, "THE BOX ON THE LEFT IS THE PATCH ON THE RIGHT.", new Rgba32(20, 20, 20, 255), 2);
            (Double MinX, Double MinY, Double MaxX, Double MaxY) Box = Bounds(Samples);
            (Double Zx, Double Zy) Zoom = DensestMiss(Samples, 40.0);
            DrawText(Image, Gap, Top - 22, "Whole field", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, Gap + PanelW + Gap, Top - 22, "Zoomed patch", new Rgba32(20, 20, 20, 255), 2);
            PaintMiss(Image, Samples, Box, Gap, Top, PanelW, PanelH, Zoom.Zx, Zoom.Zy, 40.0, true);
            PaintMiss(Image, Samples, (Zoom.Zx, Zoom.Zy, Zoom.Zx + 40.0, Zoom.Zy + 40.0), Gap + PanelW + Gap, Top, PanelW, PanelH, 0, 0, 0, false);
            DrawHeatBar(Image, Gap + (PanelW * 2) + (Gap * 2), Top + 80);
            Image.SaveAsPng(Path.Combine(ImageDir, "shop2-finish-missed.png"));
            Console.WriteLine(String.Format(
                CultureInfo.InvariantCulture,
                "Missed-depth zoom origin {0:0.0} {1:0.0}",
                Zoom.Zx,
                Zoom.Zy));
        }

        /// <summary>Paints missed points. The overview also draws the zoom box.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="Samples">Points.</param>
        /// <param name="Box">View bounds.</param>
        /// <param name="Left">Panel left.</param>
        /// <param name="Top">Panel top.</param>
        /// <param name="PanelW">Width.</param>
        /// <param name="PanelH">Height.</param>
        /// <param name="Zx">Zoom west edge. Used on the overview.</param>
        /// <param name="Zy">Zoom south edge.</param>
        /// <param name="Size">Zoom side in metres.</param>
        /// <param name="Overview">True draws every point and the box.</param>
        private static void PaintMiss
            (
            Image<Rgba32> Image,
            List<Sample> Samples,
            (Double MinX, Double MinY, Double MaxX, Double MaxY) Box,
            Int32 Left,
            Int32 Top,
            Int32 PanelW,
            Int32 PanelH,
            Double Zx,
            Double Zy,
            Double Size,
            Boolean Overview
            )
        {
            FillRect(Image, Left, Top, PanelW, PanelH, new Rgba32(250, 250, 250, 255));
            Double PxPerM = Math.Min(PanelW / Math.Max(1.0, Box.MaxX - Box.MinX), PanelH / Math.Max(1.0, Box.MaxY - Box.MinY));
            Int32 Dot = Overview ? 1 : 3;
            for (Int32 Index = 0; Index < Samples.Count; Index += 1)
            {
                Sample Sample = Samples[Index];
                if ((Sample.X < Box.MinX) || (Sample.X > Box.MaxX) || (Sample.Y < Box.MinY) || (Sample.Y > Box.MaxY))
                {
                    continue;
                }

                Int32 Px = Left + (Int32)((Sample.X - Box.MinX) * PxPerM);
                Int32 Py = Top + PanelH - (Int32)((Sample.Y - Box.MinY) * PxPerM);
                if (Sample.LeftMm <= 0.5)
                {
                    if (Overview)
                    {
                        FillRect(Image, Px, Py, 1, 1, new Rgba32(230, 230, 230, 255));
                    }

                    continue;
                }

                FillRect(Image, Px, Py, Dot, Dot, Heat(Sample.LeftMm / MISSED_SCALE_MM));
            }

            if (Overview)
            {
                Int32 X0 = Left + (Int32)((Zx - Box.MinX) * PxPerM);
                Int32 X1 = Left + (Int32)((Zx + Size - Box.MinX) * PxPerM);
                Int32 Y0 = Top + PanelH - (Int32)((Zy + Size - Box.MinY) * PxPerM);
                Int32 Y1 = Top + PanelH - (Int32)((Zy - Box.MinY) * PxPerM);
                StrokeRect(Image, X0, Y0, Math.Max(2, X1 - X0), Math.Max(2, Y1 - Y0), new Rgba32(0, 0, 0, 255));
            }
        }

        /// <summary>South-west corner of the 40 m square with the most missed depth.</summary>
        /// <param name="Samples">Points.</param>
        /// <param name="Size">Square side in metres.</param>
        /// <returns>South-west corner.</returns>
        private static (Double Zx, Double Zy) DensestMiss
            (
            List<Sample> Samples,
            Double Size
            )
        {
            (Double MinX, Double MinY, Double MaxX, Double MaxY) Box = Bounds(Samples);
            Double Best = 0.0;
            Double BestX = Box.MinX;
            Double BestY = Box.MinY;
            Double Step = 20.0;
            for (Double X = Box.MinX; X < Box.MaxX; X += Step)
            {
                for (Double Y = Box.MinY; Y < Box.MaxY; Y += Step)
                {
                    Double Sum = 0.0;
                    for (Int32 Index = 0; Index < Samples.Count; Index += 1)
                    {
                        Sample Sample = Samples[Index];
                        if ((Sample.LeftMm > 0.5)
                            && (Sample.X >= X) && (Sample.X < X + Size)
                            && (Sample.Y >= Y) && (Sample.Y < Y + Size))
                        {
                            Sum += Sample.LeftMm;
                        }
                    }

                    if (Sum > Best)
                    {
                        Best = Sum;
                        BestX = X;
                        BestY = Y;
                    }
                }
            }

            return (BestX, BestY);
        }

        /// <summary>Field bounds of the samples.</summary>
        /// <param name="Samples">Points.</param>
        /// <returns>West, south, east, north.</returns>
        private static (Double MinX, Double MinY, Double MaxX, Double MaxY) Bounds
            (
            List<Sample> Samples
            )
        {
            Double MinX = Samples[0].X;
            Double MaxX = Samples[0].X;
            Double MinY = Samples[0].Y;
            Double MaxY = Samples[0].Y;
            for (Int32 Index = 1; Index < Samples.Count; Index += 1)
            {
                if (Samples[Index].X < MinX) MinX = Samples[Index].X;
                if (Samples[Index].X > MaxX) MaxX = Samples[Index].X;
                if (Samples[Index].Y < MinY) MinY = Samples[Index].Y;
                if (Samples[Index].Y > MaxY) MaxY = Samples[Index].Y;
            }

            return (MinX, MinY, MaxX, MaxY);
        }

        /// <summary>Blue when the rule is lower than the blade, red when it is higher. Zero is white.</summary>
        /// <param name="Signed">Minus one to plus one. Values outside clamp.</param>
        /// <returns>Colour.</returns>
        private static Rgba32 Diverge
            (
            Double Signed
            )
        {
            Double T = Signed < -1.0 ? -1.0 : (Signed > 1.0 ? 1.0 : Signed);
            if (T >= 0.0)
            {
                return new Rgba32(255, (Byte)(255 - (Int32)(210 * T)), (Byte)(255 - (Int32)(210 * T)), 255);
            }

            Double A = -T;
            return new Rgba32((Byte)(255 - (Int32)(210 * A)), (Byte)(255 - (Int32)(140 * A)), 255, 255);
        }

        /// <summary>White to dark orange for depth left behind.</summary>
        /// <param name="T">Zero to one. Values above one clamp.</param>
        /// <returns>Colour.</returns>
        private static Rgba32 Heat
            (
            Double T
            )
        {
            Double U = T < 0.0 ? 0.0 : (T > 1.0 ? 1.0 : T);
            return new Rgba32(255, (Byte)(255 - (Int32)(176 * U)), (Byte)(255 - (Int32)(230 * U)), 255);
        }

        /// <summary>Vertical diverging scale labelled in millimetres.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top of the plus end.</param>
        private static void DrawDivergeBar
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y
            )
        {
            DrawText(Image, X - 4, Y - 36, "PLUS 50 MM", new Rgba32(20, 20, 20, 255), 2);
            for (Int32 Index = 0; Index < 160; Index += 1)
            {
                Double Signed = 1.0 - (Index / 79.5);
                FillRect(Image, X, Y + Index, 16, 1, Diverge(Signed));
            }

            DrawText(Image, X - 4, Y + 166, "MINUS 50 MM", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, X - 4, Y + 196, "SAME SCALE", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, X - 4, Y + 216, "BOTH MAPS", new Rgba32(20, 20, 20, 255), 2);
        }

        /// <summary>Vertical heat scale for missed depth.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        private static void DrawHeatBar
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y
            )
        {
            DrawText(Image, X - 8, Y - 36, "120 mm", new Rgba32(20, 20, 20, 255), 2);
            for (Int32 Index = 0; Index < 160; Index += 1)
            {
                FillRect(Image, X, Y + Index, 16, 1, Heat(1.0 - (Index / 159.0)));
            }

            DrawText(Image, X - 8, Y + 166, "0 mm", new Rgba32(20, 20, 20, 255), 2);
        }

        /// <summary>
        /// Line chart of credited volume over volume under the blade.
        /// Reads the text reports so both fields share one picture.
        /// </summary>
        /// <param name="ImageDir">Output folder.</param>
        /// <param name="ReportDir">This field's report folder. The sibling field is beside it.</param>
        private static void DrawVolumeChart
            (
            String ImageDir,
            String ReportDir
            )
        {
            String Root = Path.GetDirectoryName(ReportDir) ?? ReportDir;
            (Double[] X, Double[] Y) Area = ReadRatio(Path.Combine(Root, "area-c-finish", "blade-coverage.txt"));
            (Double[] X, Double[] Y) Shop = ReadRatio(Path.Combine(Root, "shop2-finish", "blade-coverage.txt"));
            if ((Area.X.Length == 0) && (Shop.X.Length == 0))
            {
                return;
            }

            const Int32 Left = 70;
            const Int32 Top = 70;
            const Int32 PlotW = 820;
            const Int32 PlotH = 420;
            Int32 Width = Left + PlotW + 40;
            Int32 Height = Top + PlotH + 70;
            using Image<Rgba32> Image = new Image<Rgba32>(Width, Height, new Rgba32(255, 255, 255, 255));
            DrawText(Image, 16, 8, "Credited volume divided by volume under the blade.", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, 16, 32, "One means the cells match the blade. The mark at 23 is the current rule.", new Rgba32(20, 20, 20, 255), 2);
            Double YMin = 0.5;
            Double YMax = 2.0;
            FillRect(Image, Left, Top, PlotW, PlotH, new Rgba32(252, 252, 252, 255));
            StrokeRect(Image, Left, Top, PlotW, PlotH, new Rgba32(40, 40, 40, 255));
            // The line at 1 is the volumes matching.
            Int32 MatchY = Top + (Int32)((YMax - 1.0) / (YMax - YMin) * PlotH);
            for (Int32 Px = Left; Px < Left + PlotW; Px += 8)
            {
                FillRect(Image, Px, MatchY, 4, 1, new Rgba32(120, 120, 120, 255));
            }

            DrawText(Image, Left + 8, MatchY - 18, "Volumes match", new Rgba32(80, 80, 80, 255), 2);
            DrawSeries(Image, Area, Left, Top, PlotW, PlotH, YMin, YMax, new Rgba32(11, 61, 145, 255));
            DrawSeries(Image, Shop, Left, Top, PlotW, PlotH, YMin, YMax, new Rgba32(198, 40, 40, 255));
            MarkCurrent(Image, Area, Left, Top, PlotW, PlotH, YMin, YMax, new Rgba32(11, 61, 145, 255));
            MarkCurrent(Image, Shop, Left, Top, PlotW, PlotH, YMin, YMax, new Rgba32(198, 40, 40, 255));
            for (Int32 Tick = 10; Tick <= 70; Tick += 10)
            {
                Int32 Px = Left + (Int32)((Tick - 10) / 60.0 * PlotW);
                FillRect(Image, Px, Top + PlotH, 1, 6, new Rgba32(40, 40, 40, 255));
                DrawText(Image, Px - 8, Top + PlotH + 10, Tick.ToString(CultureInfo.InvariantCulture), new Rgba32(20, 20, 20, 255), 2);
            }

            DrawText(Image, Left + (PlotW / 2) - 80, Top + PlotH + 36, "Threshold, percent of the cell", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, 8, Top + 8, "2.0", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, 8, MatchY - 6, "1.0", new Rgba32(20, 20, 20, 255), 2);
            DrawText(Image, 8, Top + PlotH - 14, "0.5", new Rgba32(20, 20, 20, 255), 2);
            FillRect(Image, Left + 16, Top + 16, 28, 4, new Rgba32(11, 61, 145, 255));
            DrawText(Image, Left + 52, Top + 8, "Area C Finish", new Rgba32(20, 20, 20, 255), 2);
            FillRect(Image, Left + 16, Top + 40, 28, 4, new Rgba32(198, 40, 40, 255));
            DrawText(Image, Left + 52, Top + 32, "Shop 2 Finish", new Rgba32(20, 20, 20, 255), 2);
            Image.SaveAsPng(Path.Combine(ImageDir, "volume-ratio.png"));
        }

        /// <summary>Reads threshold ratios from a blade-coverage report.</summary>
        /// <param name="Path">Report path.</param>
        /// <returns>Threshold percent and credited/swept ratio. Empty when the file is missing.</returns>
        private static (Double[] X, Double[] Y) ReadRatio
            (
            String Path
            )
        {
            if (!File.Exists(Path))
            {
                return (Array.Empty<Double>(), Array.Empty<Double>());
            }

            Double Phys = 0.0;
            List<Double> Xs = new List<Double>();
            List<Double> Ys = new List<Double>();
            foreach (String Line in File.ReadAllLines(Path))
            {
                if (Line.StartsWith("physical_cut_bcy=", StringComparison.Ordinal))
                {
                    Phys += Double.Parse(Line.Substring("physical_cut_bcy=".Length), CultureInfo.InvariantCulture);
                }
                else if (Line.StartsWith("physical_fill_bcy=", StringComparison.Ordinal))
                {
                    Phys += Double.Parse(Line.Substring("physical_fill_bcy=".Length), CultureInfo.InvariantCulture);
                }
                else
                {
                    String[] Parts = Line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if ((Parts.Length < 16)
                        || !Double.TryParse(Parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out Double Percent)
                        || !Double.TryParse(Parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out Double SimCut)
                        || !Double.TryParse(Parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out Double SimFill))
                    {
                        continue;
                    }

                    if ((Percent < 10.0) || (Percent > 70.0))
                    {
                        continue;
                    }

                    Double Sim = SimCut + SimFill;
                    if (Phys > 0.0)
                    {
                        Xs.Add(Percent);
                        Ys.Add(Sim / Phys);
                    }
                }
            }

            return (Xs.ToArray(), Ys.ToArray());
        }

        /// <summary>Draws one field's ratio line.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="Series">Points.</param>
        /// <param name="Left">Plot left.</param>
        /// <param name="Top">Plot top.</param>
        /// <param name="PlotW">Plot width.</param>
        /// <param name="PlotH">Plot height.</param>
        /// <param name="YMin">Axis minimum.</param>
        /// <param name="YMax">Axis maximum.</param>
        /// <param name="Color">Line colour.</param>
        private static void DrawSeries
            (
            Image<Rgba32> Image,
            (Double[] X, Double[] Y) Series,
            Int32 Left,
            Int32 Top,
            Int32 PlotW,
            Int32 PlotH,
            Double YMin,
            Double YMax,
            Rgba32 Color
            )
        {
            Int32 PrevX = 0;
            Int32 PrevY = 0;
            Boolean Have = false;
            for (Int32 Index = 0; Index < Series.X.Length; Index += 1)
            {
                Int32 Px = Left + (Int32)((Series.X[Index] - 10.0) / 60.0 * PlotW);
                Double Clamped = Series.Y[Index] < YMin ? YMin : (Series.Y[Index] > YMax ? YMax : Series.Y[Index]);
                Int32 Py = Top + (Int32)((YMax - Clamped) / (YMax - YMin) * PlotH);
                FillRect(Image, Px - 3, Py - 3, 7, 7, Color);
                if (Have)
                {
                    DrawLine(Image, PrevX, PrevY, Px, Py, Color);
                }

                PrevX = Px;
                PrevY = Py;
                Have = true;
            }
        }

        /// <summary>Rings the 23% point so the current rule is obvious.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="Series">Points.</param>
        /// <param name="Left">Plot left.</param>
        /// <param name="Top">Plot top.</param>
        /// <param name="PlotW">Plot width.</param>
        /// <param name="PlotH">Plot height.</param>
        /// <param name="YMin">Axis minimum.</param>
        /// <param name="YMax">Axis maximum.</param>
        /// <param name="Color">Ring colour.</param>
        private static void MarkCurrent
            (
            Image<Rgba32> Image,
            (Double[] X, Double[] Y) Series,
            Int32 Left,
            Int32 Top,
            Int32 PlotW,
            Int32 PlotH,
            Double YMin,
            Double YMax,
            Rgba32 Color
            )
        {
            for (Int32 Index = 0; Index < Series.X.Length; Index += 1)
            {
                if (Math.Abs(Series.X[Index] - 23.0) > 0.1)
                {
                    continue;
                }

                Int32 Px = Left + (Int32)((Series.X[Index] - 10.0) / 60.0 * PlotW);
                Double Clamped = Series.Y[Index] < YMin ? YMin : (Series.Y[Index] > YMax ? YMax : Series.Y[Index]);
                Int32 Py = Top + (Int32)((YMax - Clamped) / (YMax - YMin) * PlotH);
                StrokeRect(Image, Px - 7, Py - 7, 15, 15, Color);
                StrokeRect(Image, Px - 8, Py - 8, 17, 17, Color);
            }
        }

        /// <summary>Fills a rectangle, clipped to the image.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        /// <param name="W">Width.</param>
        /// <param name="H">Height.</param>
        /// <param name="Color">Colour.</param>
        private static void FillRect
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y,
            Int32 W,
            Int32 H,
            Rgba32 Color
            )
        {
            Int32 X0 = X < 0 ? 0 : X;
            Int32 Y0 = Y < 0 ? 0 : Y;
            Int32 X1 = X + W;
            Int32 Y1 = Y + H;
            if (X1 > Image.Width) X1 = Image.Width;
            if (Y1 > Image.Height) Y1 = Image.Height;
            for (Int32 Py = Y0; Py < Y1; Py += 1)
            {
                for (Int32 Px = X0; Px < X1; Px += 1)
                {
                    Image[Px, Py] = Color;
                }
            }
        }

        /// <summary>Strokes a rectangle.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        /// <param name="W">Width.</param>
        /// <param name="H">Height.</param>
        /// <param name="Color">Colour.</param>
        private static void StrokeRect
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y,
            Int32 W,
            Int32 H,
            Rgba32 Color
            )
        {
            if ((W <= 0) || (H <= 0))
            {
                return;
            }

            FillRect(Image, X, Y, W, 1, Color);
            FillRect(Image, X, Y + H - 1, W, 1, Color);
            FillRect(Image, X, Y, 1, H, Color);
            FillRect(Image, X + W - 1, Y, 1, H, Color);
        }

        /// <summary>Draws a one-pixel line.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X0">Start x.</param>
        /// <param name="Y0">Start y.</param>
        /// <param name="X1">End x.</param>
        /// <param name="Y1">End y.</param>
        /// <param name="Color">Colour.</param>
        private static void DrawLine
            (
            Image<Rgba32> Image,
            Int32 X0,
            Int32 Y0,
            Int32 X1,
            Int32 Y1,
            Rgba32 Color
            )
        {
            Int32 Dx = Math.Abs(X1 - X0);
            Int32 Dy = Math.Abs(Y1 - Y0);
            Int32 Sx = X0 < X1 ? 1 : -1;
            Int32 Sy = Y0 < Y1 ? 1 : -1;
            Int32 Err = Dx - Dy;
            while (true)
            {
                if ((X0 >= 0) && (Y0 >= 0) && (X0 < Image.Width) && (Y0 < Image.Height))
                {
                    Image[X0, Y0] = Color;
                }

                if ((X0 == X1) && (Y0 == Y1))
                {
                    break;
                }

                Int32 Twice = Err * 2;
                if (Twice > -Dy)
                {
                    Err -= Dy;
                    X0 += Sx;
                }

                if (Twice < Dx)
                {
                    Err += Dx;
                    Y0 += Sy;
                }
            }
        }

        /// <summary>Draws text with a 5 by 7 bitmap font, scaled up.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        /// <param name="Text">Words. Unknown letters are skipped.</param>
        /// <param name="Color">Ink.</param>
        /// <param name="Scale">Pixels per font pixel.</param>
        private static void DrawText
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y,
            String Text,
            Rgba32 Color,
            Int32 Scale
            )
        {
            Int32 Cursor = X;
            String Upper = Text.ToUpperInvariant();
            for (Int32 Index = 0; Index < Upper.Length; Index += 1)
            {
                DrawGlyph(Image, Cursor, Y, Upper[Index], Color, Scale);
                Cursor += 6 * Scale;
            }
        }

        /// <summary>Draws one glyph.</summary>
        /// <param name="Image">Destination.</param>
        /// <param name="X">Left.</param>
        /// <param name="Y">Top.</param>
        /// <param name="Char">Character.</param>
        /// <param name="Color">Ink.</param>
        /// <param name="Scale">Scale.</param>
        private static void DrawGlyph
            (
            Image<Rgba32> Image,
            Int32 X,
            Int32 Y,
            Char Char,
            Rgba32 Color,
            Int32 Scale
            )
        {
            String Rows = Glyph(Char);
            if (Rows.Length == 0)
            {
                return;
            }

            for (Int32 Row = 0; Row < 7; Row += 1)
            {
                for (Int32 Col = 0; Col < 5; Col += 1)
                {
                    if (Rows[(Row * 5) + Col] == '1')
                    {
                        FillRect(Image, X + (Col * Scale), Y + (Row * Scale), Scale, Scale, Color);
                    }
                }
            }
        }

        /// <summary>5 by 7 glyph, 35 characters of 0 and 1, row by row.</summary>
        /// <param name="Char">Character.</param>
        /// <returns>Bits, or empty when the font has no glyph.</returns>
        private static String Glyph
            (
            Char Char
            )
        {
            switch (Char)
            {
                case ' ': return "00000000000000000000000000000000000";
                case 'A': return "01110010011000111111100011000110001";
                case 'B': return "11110100011111010001100011111011110";
                case 'C': return "01111100001000010000100001000001111";
                case 'D': return "11110100011000110001100011111010000";
                case 'E': return "11111100001111010000100001111110000";
                case 'F': return "11111100001111010000100001000010000";
                case 'G': return "01111100001000010111100011000101110";
                case 'H': return "10001100011111110001100011000110001";
                case 'I': return "01110001000010000100001000010001110";
                case 'K': return "10001100101010011000101001001010001";
                case 'L': return "10000100001000010000100001111110000";
                case 'M': return "10001110111010110001100011000110001";
                case 'N': return "10001110011010110011100011000110001";
                case 'O': return "01110100011000110001100010111000000";
                case 'P': return "11110100011000111110100001000010000";
                case 'R': return "11110100011000111110101001001010001";
                case 'S': return "01111100000111000001100010111100000";
                case 'T': return "11111001000010000100001000010000100";
                case 'U': return "10001100011000110001100010111000000";
                case 'V': return "10001100011000110001010100101000100";
                case 'W': return "10001100011000110101101011010100010";
                case 'X': return "10001010100010000100010101000110001";
                case 'Y': return "10001010100010000100001000010000100";
                case 'Z': return "11111000010001000100010001000011111";
                case '0': return "01110100011001110101100010111000000";
                case '1': return "00100011000010000100001000011100100";
                case '2': return "01110100010000100100100001000011111";
                case '3': return "11110000100001000110000101110000000";
                case '4': return "00010001100101010010111110001000010";
                case '5': return "11111100001111000001100010111100000";
                case '6': return "00110010001000011110100011000101110";
                case '7': return "11111000010001000100010000100001000";
                case '8': return "01110100010111010001100010111000000";
                case '9': return "01110100011000101110000100010001100";
                case '.': return "00000000000000000000000000000000100";
                case ',': return "00000000000000000000000000100001000";
                case ':': return "00000001000000000000001000000000000";
                case '-': return "00000000000011111000000000000000000";
                case '%': return "11001001010010000100001001010010011";
                default: return String.Empty;
            }
        }
    }
}

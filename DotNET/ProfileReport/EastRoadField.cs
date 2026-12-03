using HaulBuilder;

namespace ProfileReport
{
    /// <summary>
    /// Places the east-west road and centre well pad used as the cross-road reference field.
    /// The geometry matches Shop2EastRoad in the main checkout: one lane, 8.5 ft roadbed,
    /// due west from the eastern edge to the field centre, with a 45 ft pad.
    /// </summary>
    internal static class EastRoadField
    {
        /// <summary>One blade. A local roadbed, not the 14 ft NRCS minimum.</summary>
        private const Double LANE_FT = 8.5;

        /// <summary>
        /// Adds the road and the pad to an otherwise default option set.
        /// </summary>
        /// <param name="Options">Options whose AGD path is already set. Roads and pads are appended.</param>
        public static void Apply
            (
            HaulBuilderOptions Options
            )
        {
            AgdField Field = Agd.Parse(Options.AgdPath);
            (Double X, Double Y) East;
            (Double X, Double Y) Centre;
            if (Field.Boundary.Count >= 3)
            {
                List<(Double X, Double Y)> Ring = GridMath.OrderBoundaryRing(Field.Boundary);
                Centre = Centroid(Ring);
                if (!GridMath.PointInPolygon(Centre.X, Centre.Y, Ring))
                {
                    Centre = VertexMean(Ring);
                }

                if (!TryEastEdge(Ring, Centre, out East))
                {
                    throw new InvalidOperationException("No east boundary was found from the field centre.");
                }
            }
            else
            {
                // The Shop 2 has no boundary ring. The east edge is the valid grid at the centre's northing.
                Grid Placed = GridMath.BuildGrid(
                    Field,
                    Options.GridSizeFt,
                    Options.SwellFactor,
                    Options.CutFillRatio,
                    Options.MaxDepthMm);
                if (!TryDueWest(Placed, out East, out Centre))
                {
                    throw new InvalidOperationException("The grid has no east edge at the field centre.");
                }
            }

            RoadCentreline Road = new RoadCentreline(new List<(Double X, Double Y)>
            {
                East,
                Centre,
            })
            {
                MinLanes = 1,
                MinRoadbedFt = LANE_FT,
                HeightFt = 1.0,
                SideSlope = 3.0,
            };
            Options.Roads.Add(Road);
            WellPad Pad = new WellPad(Centre.X, Centre.Y)
            {
                DesignTurnRadiusFt = 42.0,
                ClearanceFt = 3.0,
                HeightFt = 1.0,
                SideSlope = 3.0,
            };
            Options.WellPads.Add(Pad);
            Console.WriteLine(String.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "East road {0:F1},{1:F1} to {2:F1},{3:F1}. Pad at the centre.",
                East.X,
                East.Y,
                Centre.X,
                Centre.Y));
        }

        /// <summary>
        /// Due-west road from the eastern edge of the centre's row to the mean of the valid cells.
        /// </summary>
        /// <param name="Grid">Built field grid.</param>
        /// <param name="East">Eastern edge at the centre's northing.</param>
        /// <param name="Centre">Field centre.</param>
        /// <returns>True when that row has field east of the centre.</returns>
        private static Boolean TryDueWest
            (
            Grid Grid,
            out (Double X, Double Y) East,
            out (Double X, Double Y) Centre
            )
        {
            East = (0.0, 0.0);
            Centre = (0.0, 0.0);
            Double SumX = 0.0;
            Double SumY = 0.0;
            Int32 Count = 0;
            for (Int32 By = 0; By < Grid.Height; By += 1)
            {
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[By, Bx])
                    {
                        continue;
                    }

                    SumX += Grid.CenterX[By, Bx];
                    SumY += Grid.CenterY[By, Bx];
                    Count += 1;
                }
            }

            if (Count == 0)
            {
                return false;
            }

            Centre = (SumX / Count, SumY / Count);
            Int32 Row = (Int32)Math.Floor((Centre.Y - Grid.MinY) / Grid.GridSizeM);
            Int32 Column = (Int32)Math.Floor((Centre.X - Grid.MinX) / Grid.GridSizeM);
            Row = Math.Clamp(Row, 0, Grid.Height - 1);
            Column = Math.Clamp(Column, 0, Grid.Width - 1);
            if (!Grid.Valid[Row, Column])
            {
                Int32 Best = -1;
                Int32 BestDistance = Int32.MaxValue;
                for (Int32 Bx = 0; Bx < Grid.Width; Bx += 1)
                {
                    if (!Grid.Valid[Row, Bx])
                    {
                        continue;
                    }

                    Int32 Distance = Math.Abs(Bx - Column);
                    if (Distance < BestDistance)
                    {
                        Best = Bx;
                        BestDistance = Distance;
                    }
                }

                if (Best < 0)
                {
                    return false;
                }

                Column = Best;
                Centre = (Grid.CenterX[Row, Column], Centre.Y);
            }

            Int32 EastColumn = Column;
            while (((EastColumn + 1) < Grid.Width) && Grid.Valid[Row, EastColumn + 1])
            {
                EastColumn += 1;
            }

            Double EdgeX = Grid.MinX + ((EastColumn + 1) * Grid.GridSizeM);
            if (EdgeX <= (Centre.X + 1.0))
            {
                return false;
            }

            East = (EdgeX, Centre.Y);
            return true;
        }

        /// <summary>Area centroid of a ring, or the vertex mean when the ring has no area.</summary>
        /// <param name="Ring">Boundary ring.</param>
        /// <returns>The centroid.</returns>
        private static (Double X, Double Y) Centroid
            (
            List<(Double X, Double Y)> Ring
            )
        {
            Double TwiceArea = 0.0;
            Double Cx = 0.0;
            Double Cy = 0.0;
            for (Int32 Index = 0; Index < Ring.Count; Index += 1)
            {
                (Double X, Double Y) A = Ring[Index];
                (Double X, Double Y) B = Ring[(Index + 1) % Ring.Count];
                Double Cross = (A.X * B.Y) - (B.X * A.Y);
                TwiceArea += Cross;
                Cx += (A.X + B.X) * Cross;
                Cy += (A.Y + B.Y) * Cross;
            }

            if (Math.Abs(TwiceArea) < 1e-6)
            {
                return VertexMean(Ring);
            }

            return (Cx / (3.0 * TwiceArea), Cy / (3.0 * TwiceArea));
        }

        /// <summary>Mean of the ring vertices.</summary>
        /// <param name="Ring">Boundary ring.</param>
        /// <returns>The mean.</returns>
        private static (Double X, Double Y) VertexMean
            (
            List<(Double X, Double Y)> Ring
            )
        {
            Double X = 0.0;
            Double Y = 0.0;
            foreach ((Double X, Double Y) Point in Ring)
            {
                X += Point.X;
                Y += Point.Y;
            }

            return (X / Ring.Count, Y / Ring.Count);
        }

        /// <summary>Nearest boundary hit of a ray due east from the centre.</summary>
        /// <param name="Ring">Boundary ring.</param>
        /// <param name="Centre">Field centre.</param>
        /// <param name="Hit">The boundary point.</param>
        /// <returns>True when the ray meets the boundary.</returns>
        private static Boolean TryEastEdge
            (
            List<(Double X, Double Y)> Ring,
            (Double X, Double Y) Centre,
            out (Double X, Double Y) Hit
            )
        {
            Double Best = Double.PositiveInfinity;
            Hit = Centre;
            Boolean Found = false;
            for (Int32 Index = 0; Index < Ring.Count; Index += 1)
            {
                (Double X, Double Y) A = Ring[Index];
                (Double X, Double Y) B = Ring[(Index + 1) % Ring.Count];
                if ((A.Y > Centre.Y) == (B.Y > Centre.Y))
                {
                    continue;
                }

                Double T = (Centre.Y - A.Y) / (B.Y - A.Y);
                Double X = A.X + (T * (B.X - A.X));
                if ((X > (Centre.X + 1e-4)) && (X < Best))
                {
                    Best = X;
                    Hit = (X, Centre.Y);
                    Found = true;
                }
            }

            return Found;
        }
    }
}

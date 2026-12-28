namespace HaulBuilder
{
    /// <summary>A straight run of lanes that must line up with a road or a pad.</summary>
    /// <param name="Surface">Surface number the lanes build.</param>
    /// <param name="X">A place on the middle of the run.</param>
    /// <param name="Y">A place on the middle of the run.</param>
    /// <param name="Heading">Direction of the lanes, in radians from east.</param>
    /// <param name="HalfLength">Half the length of the run.</param>
    /// <param name="Lanes">Blade widths across the run.</param>
    /// <param name="Follows">The guide this one carries on from at a bend in a road, or -1.</param>
    /// <param name="Beyond">How far each end of the run reaches past the road vertex there, in metres.</param>
    internal readonly record struct LaneGuide(Int32 Surface, Double X, Double Y, Double Heading, Double HalfLength, Int32 Lanes, Int32 Follows = -1, Double Beyond = 0.0);

    /// <summary>What was built for one road or pad.</summary>
    public sealed class RaisedSurface
    {
        /// <summary>Gets the name used in reports.</summary>
        public String Name { get; internal init; } = String.Empty;

        /// <summary>Gets the surface number its survey points carry.</summary>
        public Int32 Surface { get; internal init; }

        /// <summary>Gets the flat height the scraper builds, in metres above the field. The blade shapes the crown and slopes from it.</summary>
        public Double BuildHeightM { get; internal init; }

        /// <summary>Gets the width of the flat, in metres. For a pad this is the diameter.</summary>
        public Double WidthM { get; internal init; }

        /// <summary>Gets the bank yards needed.</summary>
        public Double FillBcy { get; internal set; }

        /// <summary>Gets the share of its survey points that finished within the tolerance.</summary>
        public Double FinishedShare { get; internal set; }

        /// <summary>Gets the bank yards still missing when hauling stopped.</summary>
        public Double FillLeftBcy { get; internal set; }

        /// <summary>Gets the bank yards around the well casing that have to be placed by hand.</summary>
        public Double HandFillBcy { get; internal set; }
    }

    /// <summary>
    /// Raises roads and pads above the field design, then lowers the whole field just enough to supply the dirt.
    /// The scraper builds a flat with the same volume as the finished crowned section.
    /// </summary>
    internal sealed class RoadPads
    {
        /// <summary>Lanes added along each side of a road, so no field is missed beside an angled one.</summary>
        private const Int32 SHOULDER_LANES = 2;

        /// <summary>Lanes run past a well at this many evenly spaced angles, on both sides of it.</summary>
        private const Int32 WELL_ANGLES = 4;

        /// <summary>The nearest lane stays this much further from a well than it has to.</summary>
        private const Double WELL_SLACK_M = 0.35;

        /// <summary>Surface number of ground the machine never works: what it cannot reach beside a well, and keep-out areas.</summary>
        public const Int32 HAND = -1;

        public List<RaisedSurface> Surfaces { get; } = new List<RaisedSurface>();

        public List<LaneGuide> Guides { get; } = new List<LaneGuide>();

        public List<(Double X, Double Y, Double Radius)> Wells { get; } = new List<(Double X, Double Y, Double Radius)>();

        /// <summary>Metres the field design was lowered to supply the roads and pads.</summary>
        public Double FieldLoweredM { get; private set; }

        public static RoadPads Apply(Ground Ground, HaulBuilderOptions Options, Machine Machine)
        {
            RoadPads Built = new RoadPads();
            if ((Options.Roads.Count == 0) && (Options.WellPads.Count == 0))
            {
                return Built;
            }

            Double[] Raise = new Double[Ground.Count];
            for (Int32 R = 0; R < Options.Roads.Count; R += 1)
            {
                Built.AddRoad(Ground, Options, Machine, Options.Roads[R], R + 1, Raise);
            }

            for (Int32 P = 0; P < Options.WellPads.Count; P += 1)
            {
                Built.AddPad(Ground, Options, Machine, Options.WellPads[P], P + 1, Raise);
            }

            Built.Balance(Ground, Machine, Raise, null);
            Ground.Rise = Built.Surfaces.Select(S => S.BuildHeightM).Prepend(0.0).ToArray();
            return Built;
        }

        /// <summary>Enough whole blade widths that the finished top, after one side slope is trimmed, is the roadbed.</summary>
        public static Int32 LanesAcross(RoadCentreline Road, HaulBuilderOptions Options, Machine Machine)
        {
            Double Height = (Road.HeightFt ?? Options.RoadHeightFt) * Constants.FEET_TO_METERS;
            Double Side = Road.SideSlope ?? Options.RoadSideSlope;
            Double Bed = (Road.MinRoadbedFt ?? Options.RoadMinRoadbedFt) * Constants.FEET_TO_METERS;
            Int32 Lanes = Math.Max(1, (Int32)Math.Ceiling(((Bed + (Side * Height)) / Machine.Blade) - 1e-6));
            return Math.Max(Lanes, Road.MinLanes ?? Options.RoadMinLanes);
        }

        private void AddRoad(Ground Ground, HaulBuilderOptions Options, Machine Machine, RoadCentreline Road, Int32 Number, Double[] Raise)
        {
            Double Lane = Machine.Blade;
            Double Height = (Road.HeightFt ?? Options.RoadHeightFt) * Constants.FEET_TO_METERS;
            Double Side = Road.SideSlope ?? Options.RoadSideSlope;
            Double Cross = (Road.CrossSlopePct ?? Options.RoadCrossSlopePct) / 100.0;
            Int32 Lanes = LanesAcross(Road, Options, Machine);
            Double Half = Lanes * Lane * Constants.HALF_SCALE;
            Double Top = Math.Max(0.0, (Lanes * Lane) - (Side * Height));
            Double Section = (Height * Top) + (Cross * Top * Top * 0.25) + (Side * Height * Height);
            Double Flat = Section / (Lanes * Lane);
            Int32 Surface = Surfaces.Count + 1;
            Surfaces.Add(new RaisedSurface
            {
                Name = String.IsNullOrWhiteSpace(Road.Name) ? "Road " + Number : Road.Name,
                Surface = Surface,
                BuildHeightM = Flat,
                WidthM = Lanes * Lane,
            });
            Int32 Before = -1;
            for (Int32 V = 1; V < Road.Vertices.Count; V += 1)
            {
                Double Ax = Road.Vertices[V - 1].X - Ground.OriginX;
                Double Ay = Road.Vertices[V - 1].Y - Ground.OriginY;
                Double Bx = Road.Vertices[V].X - Ground.OriginX;
                Double By = Road.Vertices[V].Y - Ground.OriginY;
                Double Length = Geometry.Distance(Ax, Ay, Bx, By);
                if (Length < 0.1)
                {
                    continue;
                }

                Double Ux = (Bx - Ax) / Length;
                Double Uy = (By - Ay) / Length;
                for (Int32 I = 0; I < Ground.Count; I += 1)
                {
                    Double Dx = Ground.X[I] - Ax;
                    Double Dy = Ground.Y[I] - Ay;
                    Double Along = (Dx * Ux) + (Dy * Uy);
                    Double Across = (Dy * Ux) - (Dx * Uy);

                    // A bend is squared off by half a road so the two runs meet.
                    Double Start = (V > 1) ? -Half : 0.0;
                    Double End = (V < Road.Vertices.Count - 1) ? Length + Half : Length;
                    if (!Ground.KeptOut[I] && (Math.Abs(Across) <= Half) && (Along >= Start) && (Along <= End) && (Flat > Raise[I]))
                    {
                        Raise[I] = Flat;
                        Ground.Surface[I] = Surface;
                    }
                }

                Guides.Add(new LaneGuide(
                    Surface,
                    (Ax + Bx) * Constants.HALF_SCALE,
                    (Ay + By) * Constants.HALF_SCALE,
                    Math.Atan2(By - Ay, Bx - Ax),
                    (Length * Constants.HALF_SCALE) + Half,
                    Lanes + (2 * SHOULDER_LANES),
                    Before,
                    Half));
                Before = Guides.Count - 1;
            }
        }

        private void AddPad(Ground Ground, HaulBuilderOptions Options, Machine Machine, WellPad Pad, Int32 Number, Double[] Raise)
        {
            Double Height = (Pad.HeightFt ?? Options.RoadHeightFt) * Constants.FEET_TO_METERS;
            Double Side = Pad.SideSlope ?? Options.PadSideSlope;
            Double Slope = (Pad.SlopeAwayPct ?? Options.PadSlopeAwayPct) / 100.0;
            Double Top = ((Pad.DesignTurnRadiusFt ?? Options.PadDesignTurnRadiusFt) + (Pad.ClearanceFt ?? Options.PadClearanceFt)) * Constants.FEET_TO_METERS;
            Double Casing = (Pad.ExclusionRadiusFt ?? Options.PadExclusionRadiusFt) * Constants.FEET_TO_METERS;
            Double Reach = Side * Height;
            Double Radius = Top + (Reach * Constants.HALF_SCALE);

            // Volume of the finished cone and its side slope, spread flat over the pad.
            Double Volume = (Math.PI * Top * Top * (Height + (Slope * Top / 3.0)))
                + (Math.PI * Height * Reach * (Top + (Reach / 3.0)));
            Double Flat = Volume / (Math.PI * Radius * Radius);
            Double X = Pad.X - Ground.OriginX;
            Double Y = Pad.Y - Ground.OriginY;
            Int32 Surface = Surfaces.Count + 1;
            Double Hand = 0.0;

            // The inside edge of the blade when the machine passes as close to the well as it may.
            Double Nearest = Casing + Machine.HalfWidth + WELL_SLACK_M - (Machine.Blade * Constants.HALF_SCALE);
            (Double X, Double Y, Double Nearest)? Point = null;
            if (Options.Pivot != null)
            {
                Double Keep = (Options.Pivot.PointClearanceFt * Constants.FEET_TO_METERS) + Machine.HalfWidth + WELL_SLACK_M - (Machine.Blade * Constants.HALF_SCALE);
                Point = (Options.Pivot.X - Ground.OriginX, Options.Pivot.Y - Ground.OriginY, Keep);
            }

            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                Double Distance = Geometry.Distance(X, Y, Ground.X[I], Ground.Y[I]);
                if (Ground.KeptOut[I] || (Distance > Radius) || (Flat < Raise[I]))
                {
                    continue;
                }

                Raise[I] = Flat;
                Ground.Surface[I] = Surface;

                if ((Distance < Nearest) || ((Point != null) && (Geometry.Distance(Point.Value.X, Point.Value.Y, Ground.X[I], Ground.Y[I]) < Point.Value.Nearest)))
                {
                    Ground.Surface[I] = HAND;
                    Hand += Math.Max(0.0, Flat - Ground.Delta[I]) * Ground.YardsPerMetre * Machine.Shrink;
                }
            }

            Surfaces.Add(new RaisedSurface
            {
                Name = "Pad " + Number,
                Surface = Surface,
                BuildHeightM = Flat,
                WidthM = 2.0 * Radius,
                HandFillBcy = Hand,
            });
            Wells.Add((X, Y, Casing + Machine.HalfWidth));
            Double Heading = NearestRoadHeading(Ground, Options, Pad);

            // Straight lanes cannot reach round a well at one angle, but several angles between them can.
            // The well also stops the machine driving straight up a road onto its pad, so these lanes carry on
            // far enough past the pad to build the end of the road.
            Double Reaches = Radius + (Machine.Lead * Constants.HALF_SCALE) + Machine.Radius;

            for (Int32 A = 0; A < WELL_ANGLES; A += 1)
            {
                Double Angle = Heading + (A * Math.PI / WELL_ANGLES);
                (Double Sin, Double Cos) = Math.SinCos(Angle);
                foreach (Int32 Way in new[] { 1, -1 })
                {
                    // Start the lanes beyond the pivot point as well, when it stands on this side of the pad.
                    Double Inside = Nearest;
                    if ((Point != null) && (Geometry.Distance(X, Y, Point.Value.X, Point.Value.Y) < Radius))
                    {
                        Inside = Math.Max(Inside, (Way * (((Point.Value.Y - Y) * Cos) - ((Point.Value.X - X) * Sin))) + Point.Value.Nearest);
                    }

                    Int32 Lanes = (Int32)Math.Ceiling((Reaches - Inside) / Machine.Blade);
                    Double Middle = Way * (Inside + (Lanes * Machine.Blade * Constants.HALF_SCALE));
                    Guides.Add(new LaneGuide(Surface, X - (Middle * Sin), Y + (Middle * Cos), Angle, Reaches, Lanes));
                }
            }
        }

        /// <summary>A pad is worked in line with the road that reaches it.</summary>
        private static Double NearestRoadHeading(Ground Ground, HaulBuilderOptions Options, WellPad Pad)
        {
            Double Best = Double.MaxValue;
            Double Heading = 0.0;
            foreach (RoadCentreline Road in Options.Roads)
            {
                for (Int32 V = 1; V < Road.Vertices.Count; V += 1)
                {
                    (Double X, Double Y) A = Road.Vertices[V - 1];
                    (Double X, Double Y) B = Road.Vertices[V];
                    Double Distance = Geometry.ToSegment(Pad.X, Pad.Y, A.X, A.Y, B.X, B.Y);
                    if (Distance < Best)
                    {
                        Best = Distance;
                        Heading = Math.Atan2(B.Y - A.Y, B.X - A.X);
                    }
                }
            }

            return (Best < Double.MaxValue) ? Heading : FieldLanes.DominantHeading(Ground);
        }

        /// <summary>
        /// Balances the field again over the ground the machine can work. Dirt it cannot reach supplies no road.
        /// Where it can work depends on the roads, so this comes after the lanes are ruled.
        /// </summary>
        public void BalanceReachable(Ground Ground, Machine Machine, Boolean[] Reachable)
        {
            if (Surfaces.Count > 0)
            {
                Balance(Ground, Machine, new Double[Ground.Count], Reachable);
            }
        }

        /// <summary>Raises the roads and pads, and moves the whole field up or down until its cut makes its fill.</summary>
        private void Balance(Ground Ground, Machine Machine, Double[] Raise, Boolean[]? Only)
        {
            Double Surplus(Double Lower)
            {
                Double Cut = 0.0;
                Double Fill = 0.0;
                for (Int32 I = 0; I < Ground.Count; I += 1)
                {
                    if (Ground.KeptOut[I] || ((Only != null) && !Only[I]))
                    {
                        continue;
                    }

                    Double Delta = Ground.Delta[I] + Lower - Raise[I];
                    if (Delta > 0.0)
                    {
                        Cut += Delta;
                    }
                    else
                    {
                        Fill -= Delta;
                    }
                }

                return Cut - (Fill * Machine.Shrink);
            }

            Double Low = -1.0;
            Double High = 1.0;
            for (Int32 Step = 0; Step < 60; Step += 1)
            {
                Double Middle = (Low + High) * Constants.HALF_SCALE;
                if (Surplus(Middle) > 0.0)
                {
                    High = Middle;
                }
                else
                {
                    Low = Middle;
                }
            }

            Double Lowered = (Low + High) * Constants.HALF_SCALE;
            FieldLoweredM += Lowered;
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                Ground.Delta[I] += Lowered - Raise[I];
                if (Ground.Surface[I] == HAND)
                {
                    // Placed by hand or kept out of, so it is no part of the haul plan.
                    Ground.Delta[I] = 0.0;
                }
            }

            foreach (RaisedSurface Surface in Surfaces)
            {
                Surface.FillBcy = Missing(Ground, Machine, Surface.Surface, 0.0);
            }
        }

        /// <summary>Bank yards a road or pad still needs.</summary>
        public static Double Missing(Ground Ground, Machine Machine, Int32 Surface, Double Tolerance)
        {
            Double Sum = 0.0;
            for (Int32 I = 0; I < Ground.Count; I += 1)
            {
                if ((Ground.Surface[I] == Surface) && (Ground.Delta[I] < -Tolerance))
                {
                    Sum -= Ground.Delta[I];
                }
            }

            return Sum * Ground.YardsPerMetre * Machine.Shrink;
        }
    }
}

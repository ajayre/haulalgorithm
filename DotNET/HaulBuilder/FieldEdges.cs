namespace HaulBuilder
{
    /// <summary>
    /// Finds the straight stretches of the field edge, and the straight sides of the keep-out areas, and rules a few lanes along each.
    /// Lanes that meet an edge at a slant stop short of it, because the machine needs room to get on and off, and
    /// that leaves a strip nobody can work. Lanes that run along the edge reach it.
    /// They are only more lanes to choose from. The planner uses them where they are the cheapest way to move dirt.
    /// </summary>
    internal static class FieldEdges
    {
        /// <summary>Lanes along each edge. Together they are about as wide as the strip slanting lanes cannot reach.</summary>
        private const Int32 LANES = 6;

        /// <summary>The shortest stretch worth lanes, in machine lengths: one to get on, one to work, one to get off.</summary>
        private const Double SHORTEST_IN_MACHINES = 3.0;

        /// <summary>How far the real edge may stray from the straight line that stands in for it.</summary>
        private const Double STRAY_M = 1.5;

        /// <summary>The map of the field reaches this many survey spacings past the edge the blade works to.</summary>
        private const Double MAP_BEYOND_SPACINGS = Clearance.BEYOND_SPACINGS - Constants.HALF_SCALE;

        /// <summary>
        /// The shortest side of a keep-out area worth lanes, in machine lengths. It can be far shorter than an edge,
        /// because there is field past both ends of it to get on and off in.
        /// </summary>
        private const Double SHORTEST_SIDE_IN_MACHINES = 0.5;

        /// <summary>How far the lanes beside a keep-out area run on past its corners, in machine lengths.</summary>
        private const Double PAST_CORNER_IN_MACHINES = 1.0;

        /// <summary>Gap between the places put along the sides of a keep-out area. The map of the room is no finer.</summary>
        private const Double STEP_M = 0.5;

        public static List<LaneGuide> Find(Clearance Room, Ground Ground, Machine Machine)
        {
            List<LaneGuide> Guides = new List<LaneGuide>();
            Double Shortest = SHORTEST_IN_MACHINES * Machine.Lead;
            Double Inward = (MAP_BEYOND_SPACINGS * Ground.Spacing) + (LANES * Machine.Blade * Constants.HALF_SCALE);
            foreach (List<(Double X, Double Y)> Ring in Room.Outlines())
            {
                foreach (List<(Double X, Double Y)> Stretch in Stretches(Ring, Shortest))
                {
                    // The field is on the left going round.
                    (Double X, Double Y, Double Heading, Double HalfLength) Line = Fit(Stretch);
                    (Double Uy, Double Ux) = Math.SinCos(Line.Heading);
                    Guides.Add(new LaneGuide(Ground.FIELD, Line.X - (Uy * Inward), Line.Y + (Ux * Inward), Line.Heading, Line.HalfLength, LANES));
                }
            }

            // The inside lane is as close as the machine may go.
            Double Away = Math.Max(Machine.HalfWidth, Machine.Blade * Constants.HALF_SCALE) + STEP_M + ((LANES - 1) * Machine.Blade * Constants.HALF_SCALE);
            foreach (List<(Double X, Double Y)> Area in Room.KeepOuts.Where(Area => Area.Count > 2))
            {
                foreach (List<(Double X, Double Y)> Side in Stretches(Around(Area), SHORTEST_SIDE_IN_MACHINES * Machine.Lead))
                {
                    (Double X, Double Y, Double Heading, Double HalfLength) Line = Fit(Side);
                    (Double Uy, Double Ux) = Math.SinCos(Line.Heading);

                    // Where the side bulges past its straight line, the lanes have to clear the bulge.
                    Double Clear = Away + Side.Max(P => ((P.Y - Line.Y) * Ux) - ((P.X - Line.X) * Uy));
                    Guides.Add(new LaneGuide(
                        Ground.FIELD,
                        Line.X - (Uy * Clear),
                        Line.Y + (Ux * Clear),
                        Line.Heading,
                        Line.HalfLength + (PAST_CORNER_IN_MACHINES * Machine.Lead),
                        LANES));
                }
            }

            return Guides;
        }

        /// <summary>Places close together all the way round a keep-out area, going round with the field on the left.</summary>
        private static List<(Double X, Double Y)> Around(List<(Double X, Double Y)> Area)
        {
            List<(Double X, Double Y)> Ring = new List<(Double X, Double Y)>();
            Double Twice = 0.0;
            for (Int32 I = 0; I < Area.Count; I += 1)
            {
                (Double X, Double Y) A = Area[I];
                (Double X, Double Y) B = Area[(I + 1) % Area.Count];
                Twice += (A.X * B.Y) - (B.X * A.Y);
                Int32 Steps = Math.Max(1, (Int32)Math.Ceiling(Geometry.Distance(A.X, A.Y, B.X, B.Y) / STEP_M));
                for (Int32 Step = 0; Step < Steps; Step += 1)
                {
                    Ring.Add((A.X + ((B.X - A.X) * Step / Steps), A.Y + ((B.Y - A.Y) * Step / Steps)));
                }
            }

            if (Twice > 0.0)
            {
                Ring.Reverse();
            }

            return Ring;
        }

        /// <summary>The nearly straight stretches of a ring that are long enough, each with the places at both of its ends.</summary>
        private static IEnumerable<List<(Double X, Double Y)>> Stretches(List<(Double X, Double Y)> Ring, Double Shortest)
        {
            // Two places far apart are certain to be corners, or near enough.
            Int32 First = Furthest(Ring, Ring[0]);
            List<(Double X, Double Y)> Turned = Ring.Skip(First).Concat(Ring.Take(First + 1)).ToList();
            Int32 Second = Furthest(Turned, Turned[0]);
            List<Int32> Corners = new List<Int32>();
            Split(Turned, 0, Second, Corners);
            Split(Turned, Second, Turned.Count - 1, Corners);
            Corners.Add(Turned.Count - 1);
            for (Int32 I = 1; I < Corners.Count; I += 1)
            {
                (Double X, Double Y) A = Turned[Corners[I - 1]];
                (Double X, Double Y) B = Turned[Corners[I]];
                if (Geometry.Distance(A.X, A.Y, B.X, B.Y) >= Shortest)
                {
                    yield return Turned.GetRange(Corners[I - 1], Corners[I] - Corners[I - 1] + 1);
                }
            }
        }

        /// <summary>
        /// The straight line that lies closest to a stretch of edge, by its middle, heading and half length.
        /// The corners at its ends are often rounded, so joining them would give a line that leans.
        /// </summary>
        private static (Double X, Double Y, Double Heading, Double HalfLength) Fit(List<(Double X, Double Y)> Stretch)
        {
            Double X = Stretch.Average(P => P.X);
            Double Y = Stretch.Average(P => P.Y);
            Double Xx = Stretch.Sum(P => (P.X - X) * (P.X - X));
            Double Yy = Stretch.Sum(P => (P.Y - Y) * (P.Y - Y));
            Double Xy = Stretch.Sum(P => (P.X - X) * (P.Y - Y));
            Double Heading = Constants.HALF_SCALE * Math.Atan2(2.0 * Xy, Xx - Yy);
            (Double Sin, Double Cos) = Math.SinCos(Heading);
            Double Along((Double X, Double Y) P)
            {
                return ((P.X - X) * Cos) + ((P.Y - Y) * Sin);
            }

            Double From = Along(Stretch[0]);
            Double To = Along(Stretch[^1]);
            Double Middle = (From + To) * Constants.HALF_SCALE;
            return (X + (Middle * Cos), Y + (Middle * Sin), (To > From) ? Heading : Heading + Math.PI, Math.Abs(To - From) * Constants.HALF_SCALE);
        }

        private static Int32 Furthest(List<(Double X, Double Y)> Places, (Double X, Double Y) From)
        {
            Int32 Best = 0;
            Double Most = -1.0;
            for (Int32 I = 0; I < Places.Count; I += 1)
            {
                Double Away = Geometry.Distance(Places[I].X, Places[I].Y, From.X, From.Y);
                if (Away > Most)
                {
                    Most = Away;
                    Best = I;
                }
            }

            return Best;
        }

        /// <summary>
        /// Adds the fewest corners that keep a line near where it was, from one place up to another, without the last.
        /// </summary>
        private static void Split(List<(Double X, Double Y)> Line, Int32 From, Int32 To, List<Int32> Corners)
        {
            Int32 Worst = -1;
            Double Most = STRAY_M;
            for (Int32 I = From + 1; I < To; I += 1)
            {
                Double Off = Geometry.ToSegment(Line[I].X, Line[I].Y, Line[From].X, Line[From].Y, Line[To].X, Line[To].Y);
                if (Off > Most)
                {
                    Most = Off;
                    Worst = I;
                }
            }

            if (Worst < 0)
            {
                Corners.Add(From);
                return;
            }

            Split(Line, From, Worst, Corners);
            Split(Line, Worst, To, Corners);
        }
    }
}

namespace HaulBuilder
{
    /// <summary>A place and the direction the machine faces there, in radians from east.</summary>
    internal readonly record struct Pose(Double X, Double Y, Double Heading)
    {
        public Pose Reversed
        {
            get { return new Pose(X, Y, Heading + Math.PI); }
        }

        public Pose Ahead(Double Distance)
        {
            return new Pose(X + (Distance * Math.Cos(Heading)), Y + (Distance * Math.Sin(Heading)), Heading);
        }
    }

    /// <summary>
    /// A forward-only drive between two poses: a full-lock turn, a straight or a second turn, and a last turn.
    /// Lengths are in metres.
    /// </summary>
    internal readonly record struct Drive(Int32 Shape, Double First, Double Middle, Double Last)
    {
        public Double Turning
        {
            get { return First + Last + (Dubins.MiddleIsStraight(Shape) ? 0.0 : Middle); }
        }

        public Double Straight
        {
            get { return Dubins.MiddleIsStraight(Shape) ? Middle : 0.0; }
        }
    }

    /// <summary>Shortest forward drives for a machine with a fixed turning circle.</summary>
    internal static class Dubins
    {
        public const Int32 SHAPES = 6;

        // Each shape is three moves. 1 turns left, -1 turns right, 0 goes straight.
        private static readonly Int32[][] MOVES =
        {
            new[] { 1, 0, 1 },
            new[] { -1, 0, -1 },
            new[] { 1, 0, -1 },
            new[] { -1, 0, 1 },
            new[] { -1, 1, -1 },
            new[] { 1, -1, 1 },
        };

        public static Boolean MiddleIsStraight(Int32 Shape)
        {
            return Shape < 4;
        }

        /// <summary>Finds every drive between two poses. Returns how many there are.</summary>
        public static Int32 Between(in Pose From, in Pose To, Double Radius, Span<Drive> Found)
        {
            Double Dx = To.X - From.X;
            Double Dy = To.Y - From.Y;
            Double D = Math.Sqrt((Dx * Dx) + (Dy * Dy)) / Radius;
            Double Theta = Math.Atan2(Dy, Dx);
            Double A = Turn(From.Heading - Theta);
            Double B = Turn(To.Heading - Theta);
            (Double Sa, Double Ca) = Math.SinCos(A);
            (Double Sb, Double Cb) = Math.SinCos(B);
            Double Cab = Math.Cos(A - B);
            Int32 Count = 0;

            Double P2 = 2.0 + (D * D) - (2.0 * Cab) + (2.0 * D * (Sa - Sb));
            if (P2 >= 0.0)
            {
                Double Q = Math.Atan2(Cb - Ca, D + Sa - Sb);
                Found[Count++] = new Drive(0, Turn(Q - A) * Radius, Math.Sqrt(P2) * Radius, Turn(B - Q) * Radius);
            }

            P2 = 2.0 + (D * D) - (2.0 * Cab) + (2.0 * D * (Sb - Sa));
            if (P2 >= 0.0)
            {
                Double Q = Math.Atan2(Ca - Cb, D - Sa + Sb);
                Found[Count++] = new Drive(1, Turn(A - Q) * Radius, Math.Sqrt(P2) * Radius, Turn(Q - B) * Radius);
            }

            P2 = -2.0 + (D * D) + (2.0 * Cab) + (2.0 * D * (Sa + Sb));
            if (P2 >= 0.0)
            {
                Double P = Math.Sqrt(P2);
                Double Q = Math.Atan2(-Ca - Cb, D + Sa + Sb) - Math.Atan2(-2.0, P);
                Found[Count++] = new Drive(2, Turn(Q - A) * Radius, P * Radius, Turn(Q - B) * Radius);
            }

            P2 = -2.0 + (D * D) + (2.0 * Cab) - (2.0 * D * (Sa + Sb));
            if (P2 >= 0.0)
            {
                Double P = Math.Sqrt(P2);
                Double Q = Math.Atan2(Ca + Cb, D - Sa - Sb) - Math.Atan2(2.0, P);
                Found[Count++] = new Drive(3, Turn(A - Q) * Radius, P * Radius, Turn(B - Q) * Radius);
            }

            Double C = (6.0 - (D * D) + (2.0 * Cab) + (2.0 * D * (Sa - Sb))) / 8.0;
            if (Math.Abs(C) <= 1.0)
            {
                Double P = Turn((2.0 * Math.PI) - Math.Acos(C));
                Double T = Turn(A - Math.Atan2(Ca - Cb, D - Sa + Sb) + (P / 2.0));
                Found[Count++] = new Drive(4, T * Radius, P * Radius, Turn(A - B - T + P) * Radius);
            }

            C = (6.0 - (D * D) + (2.0 * Cab) + (2.0 * D * (Sb - Sa))) / 8.0;
            if (Math.Abs(C) <= 1.0)
            {
                Double P = Turn((2.0 * Math.PI) - Math.Acos(C));
                Double T = Turn(-A - Math.Atan2(Ca - Cb, D + Sa - Sb) + (P / 2.0));
                Found[Count++] = new Drive(5, T * Radius, P * Radius, Turn(B - A - T + P) * Radius);
            }

            return Count;
        }

        /// <summary>True when the machine has room along the whole drive.</summary>
        public static Boolean Fits(Pose At, in Drive Drive, Double Radius, Clearance Room)
        {
            Int32[] Moves = MOVES[Drive.Shape];
            return Sweep(ref At, Moves[0], Drive.First, Radius, Room)
                && Sweep(ref At, Moves[1], Drive.Middle, Radius, Room)
                && Sweep(ref At, Moves[2], Drive.Last, Radius, Room);
        }

        /// <summary>Drives one arc or straight, stopping at the first place without room.</summary>
        public static Boolean Sweep(ref Pose At, Int32 Move, Double Length, Double Radius, Clearance Room)
        {
            const Double SHORTEST_STEP = 0.75;
            Double Done = 0.0;
            while (Done < Length)
            {
                Double Free = Room.At(At.X, At.Y);
                if (Free < 0.0)
                {
                    return false;
                }

                // Nothing within the free distance can be in the way, so step that far.
                Double Step = Math.Min(Math.Max(SHORTEST_STEP, Free - 1.0), Length - Done);
                At = Advance(At, Move, Step, Radius);
                Done += Step;
            }

            return Room.At(At.X, At.Y) >= 0.0;
        }

        public static Pose Advance(in Pose At, Int32 Move, Double Length, Double Radius)
        {
            if (Move == 0)
            {
                return At.Ahead(Length);
            }

            Double Heading = At.Heading + (Move * Length / Radius);
            return new Pose(
                At.X + (Move * Radius * (Math.Sin(Heading) - Math.Sin(At.Heading))),
                At.Y - (Move * Radius * (Math.Cos(Heading) - Math.Cos(At.Heading))),
                Heading);
        }

        /// <summary>The three moves of a drive: direction and length.</summary>
        public static IEnumerable<(Int32 Move, Double Length)> Moves(Drive Drive)
        {
            Int32[] Moves = MOVES[Drive.Shape];
            yield return (Moves[0], Drive.First);
            yield return (Moves[1], Drive.Middle);
            yield return (Moves[2], Drive.Last);
        }

        private static Double Turn(Double Angle)
        {
            Angle %= 2.0 * Math.PI;
            if (Angle < 0.0)
            {
                Angle += 2.0 * Math.PI;
            }

            // A full circle that is only rounding error is no turn at all.
            return (Angle > (2.0 * Math.PI) - 1e-9) ? 0.0 : Angle;
        }
    }
}

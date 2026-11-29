using System;

namespace HaulBuilder
{
    /// <summary>
    /// The three reasons a cell can still be unroutable after a failed route is re-packed.
    /// </summary>
    internal static class RouteFailureReasons
    {
        /// <summary>No connector fits the turning radius.</summary>
        public const String TURNING_RADIUS = "unreachable under turning radius";

        /// <summary>The path leaves the field and leaving is not allowed.</summary>
        public const String OUTSIDE_FIELD = "outside field with LeaveField off";

        /// <summary>The route failed for a reason other than the radius or the field edge.</summary>
        public const String OTHER = "other";

        /// <summary>
        /// Maps a sequencer message onto one of the three reported reasons.
        /// </summary>
        /// <param name="Reason">Sequencer or connector failure text. Empty is other.</param>
        /// <param name="LeaveFieldAllowed">True when guidance may drive outside the field.</param>
        /// <returns>One of the three reason labels.</returns>
        public static String Classify
            (
            String Reason,
            Boolean LeaveFieldAllowed
            )
        {
            if (String.IsNullOrWhiteSpace(Reason))
            {
                return OTHER;
            }

            // A lineup or connector that starts outside is the leave-field case.
            Boolean Outside = Reason.IndexOf("outside", StringComparison.OrdinalIgnoreCase) >= 0;
            if (Outside && !LeaveFieldAllowed)
            {
                return OUTSIDE_FIELD;
            }

            Boolean Radius = (Reason.IndexOf("radius", StringComparison.OrdinalIgnoreCase) >= 0)
                || (Reason.IndexOf("turning", StringComparison.OrdinalIgnoreCase) >= 0)
                || (Reason.IndexOf("flexible-endpoint", StringComparison.OrdinalIgnoreCase) >= 0);
            if (Radius)
            {
                return TURNING_RADIUS;
            }

            Boolean Field = (Reason.IndexOf("field", StringComparison.OrdinalIgnoreCase) >= 0)
                || (Reason.IndexOf("boundary", StringComparison.OrdinalIgnoreCase) >= 0);
            if (Field && !LeaveFieldAllowed)
            {
                return OUTSIDE_FIELD;
            }

            return OTHER;
        }
    }
}

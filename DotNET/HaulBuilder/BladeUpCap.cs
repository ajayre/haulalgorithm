namespace HaulBuilder
{
    /// <summary>
    /// Decides whether one more detached cut piece may join a bowl that is still being grown.
    /// A cap of zero accepts every piece. This type never rewrites a haul after it has been built.
    /// </summary>
    internal static class BladeUpCap
    {
        /// <summary>
        /// True when the gap can be driven without passing the cap.
        /// A cap of zero, or a run with no scope, accepts the piece and does not count a decline.
        /// </summary>
        /// <param name="UsedM">Blade-up already accepted on this haul, in metres.</param>
        /// <param name="GapM">Blade-up to reach the piece being considered, in metres.</param>
        /// <param name="CountDecline">
        /// True when a refusal is a piece left off a haul. A volume probe passes false so it does not count.
        /// </param>
        /// <returns>True when the piece may be added.</returns>
        internal static Boolean Allows
            (
            Double UsedM,
            Double GapM,
            Boolean CountDecline = true
            )
        {
            Double CapM = SmallLoadRules.MaxBladeUpTransitM;
            // Off is unlimited. The caller adds the piece exactly as it does today.
            if (!(CapM > 0.0))
            {
                return true;
            }

            Double NextM = UsedM + (GapM > 0.0 ? GapM : 0.0);
            if (NextM <= (CapM + 1e-6))
            {
                return true;
            }

            // The piece stays on the grid for another haul. The haul already grown is not split.
            if (CountDecline)
            {
                SmallLoadRules.AddDeclinedPiece();
            }

            return false;
        }
    }
}

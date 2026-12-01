namespace HaulBuilder
{
    /// <summary>
    /// Which preset fills the planning options the caller left unset.
    /// <see cref="Finish"/> is today's plan. <see cref="Intermediate"/> is the short Area C plan.
    /// An option the caller set explicitly is not replaced.
    /// </summary>
    public enum PlanProfile
    {
        /// <summary>
        /// Grade band off, publish floor off, residue sweep off, blade-up cap off, and today's lineup.
        /// Leave-field permission stays as the caller left it.
        /// </summary>
        Finish = 0,

        /// <summary>
        /// Grade band 25 mm, publish floor 25 percent, residue sweep on, blade-up cap 30 m, and the 1 m lineup.
        /// Leave-field permission is on unless the caller set it.
        /// </summary>
        Intermediate = 1,
    }
}

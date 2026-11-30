namespace HaulBuilder
{
    /// <summary>
    /// How many routes one stage built, how many of those are still published
    /// under that stage, and how many are no longer their own haul.
    /// </summary>
    public sealed class StageRouteCount
    {
        /// <summary>
        /// Initializes one stage row.
        /// </summary>
        /// <param name="Stage">Stage name.</param>
        /// <param name="Built">Routes that stage built.</param>
        /// <param name="Published">Routes still published under that stage.</param>
        /// <param name="NotPublished">Built routes that are not still published under that stage.</param>
        /// <param name="Reason">Why a built route is no longer its own haul. Empty when none were dropped.</param>
        public StageRouteCount
            (
            String Stage,
            Int32 Built,
            Int32 Published,
            Int32 NotPublished,
            String Reason
            )
        {
            this.Stage = Stage;
            this.Built = Built;
            this.Published = Published;
            this.NotPublished = NotPublished;
            this.Reason = Reason;
        }

        /// <summary>Gets the stage name.</summary>
        public String Stage { get; }

        /// <summary>Gets how many routes the stage built.</summary>
        public Int32 Built { get; }

        /// <summary>Gets how many published hauls still carry this stage.</summary>
        public Int32 Published { get; }

        /// <summary>Gets how many built routes are not still published under this stage.</summary>
        public Int32 NotPublished { get; }

        /// <summary>Gets why those routes are no longer their own haul.</summary>
        public String Reason { get; }
    }
}

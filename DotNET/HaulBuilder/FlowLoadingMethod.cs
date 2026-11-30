namespace HaulBuilder
{
    /// <summary>
    /// How the flow stage chooses the cells of one load.
    /// </summary>
    public enum FlowLoadingMethod
    {
        /// <summary>
        /// The ribbon. A cell-level flow field picks a mouth, and the load
        /// grows back along that arrow.
        /// </summary>
        Ribbon = 0,

        /// <summary>
        /// Strip loading is parked. The code stays, and the default remains the ribbon.
        /// Pairing a cut region to a fill region by centre distance left the empty
        /// return at about 19.5 km on Shop Test Area C, against about 5.2 km for the ribbon.
        /// </summary>
        Strip = 1,
    }
}

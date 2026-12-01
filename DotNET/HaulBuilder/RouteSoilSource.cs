namespace HaulBuilder
{
    /// <summary>
    /// Where the soil on a route was last planned from.
    /// The haul stage is not enough: packing and cleanup reuse another stage's label.
    /// </summary>
    public enum RouteSoilSource
    {
        /// <summary>Not set. The check reads the haul stage instead.</summary>
        Unspecified = 0,

        /// <summary>The flow ribbon planned this soil.</summary>
        Flow = 1,

        /// <summary>A thin-cut tile planned this soil.</summary>
        ThinCut = 2,

        /// <summary>Cluster pairing planned this soil.</summary>
        Cluster = 3,

        /// <summary>End-of-job cleanup planned this soil.</summary>
        Cleanup = 4,

        /// <summary>Leftover packing moved this soil onto the route.</summary>
        Packing = 5,

        /// <summary>The soil was a scrap with no earlier route.</summary>
        Leftover = 6,

        /// <summary>The road and pad stage planned this soil.</summary>
        Road = 7,

        /// <summary>Correcting coverage planned this soil.</summary>
        Correcting = 8,

        /// <summary>The residue sweep packed this soil after the publish floor.</summary>
        Sweep = 9,
    }
}

namespace HaulBuilder
{
    /// <summary>
    /// How long the straight is before work, and whether an exit straight is drawn.
    /// <see cref="Current"/> is the equipment-length lineup. <see cref="Join1m"/> is the short join.
    /// </summary>
    public enum LineupMode
    {
        /// <summary>Equipment-length entry and exit straights. This is today's path.</summary>
        Current = 0,

        /// <summary>
        /// A 1 m entry straight where the field has room, and no exit straight after cut, fill, or grade.
        /// </summary>
        Join1m = 1,
    }
}

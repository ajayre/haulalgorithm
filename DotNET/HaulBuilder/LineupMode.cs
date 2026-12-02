namespace HaulBuilder
{
    /// <summary>
    /// Compatibility names for the two lineup lengths.
    /// <see cref="Current"/> is the equipment length at both ends. <see cref="Join1m"/> is 1 m in and no exit straight.
    /// An explicit <see cref="HaulBuilderOptions.EntryLineupFt"/> or <see cref="HaulBuilderOptions.ExitStraightFt"/> wins.
    /// </summary>
    public enum LineupMode
    {
        /// <summary>Entry and exit are the equipment length.</summary>
        Current = 0,

        /// <summary>
        /// Entry is 1 m where the field has room, and the exit straight is not drawn,
        /// except a short exit where a manual assist or a grade turn would otherwise meet the work at an angle.
        /// </summary>
        Join1m = 1,
    }
}

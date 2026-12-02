namespace HaulBuilder
{
    /// <summary>
    /// The two straights a run draws: into the work, and out of it.
    /// An unset length is the equipment length. <see cref="LineupMode.Join1m"/> is 1 m in and nothing out.
    /// An explicit length wins over the mode. The profile writes its lengths without marking them explicit.
    /// </summary>
    internal static class LineupLengths
    {
        /// <summary>
        /// Shortest entry, in feet. One metre, written the way the option is set.
        /// A shorter straight does not leave the turn tangent to the run.
        /// </summary>
        public const Double MIN_ENTRY_FT = 3.28;

        /// <summary>Shortest exit, in feet. Zero draws no straight after the blade lifts.</summary>
        public const Double MIN_EXIT_FT = 0.0;

        /// <summary>Entry straight used by <see cref="LineupMode.Join1m"/>, in metres.</summary>
        public const Double JOIN_ENTRY_M = 1.0;

        /// <summary>
        /// <see cref="JOIN_ENTRY_M"/> in feet.
        /// Multiplying by <see cref="Constants.FEET_TO_METERS"/> is one metre, apart from binary rounding.
        /// </summary>
        public static readonly Double JOIN_ENTRY_FT = JOIN_ENTRY_M / Constants.FEET_TO_METERS;

        /// <summary>
        /// Rejects an entry below one metre and an exit below zero.
        /// An unset length is not checked: it means the equipment length, which has its own check.
        /// </summary>
        /// <param name="Options">Options the run will read. Not null.</param>
        internal static void Validate
            (
            HaulBuilderOptions Options
            )
        {
            if (Options.EntryLineupFt.HasValue)
            {
                Double EntryFt = Options.EntryLineupFt.Value;
                if (!Double.IsFinite(EntryFt) || (EntryFt < MIN_ENTRY_FT))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(Options.EntryLineupFt),
                        "Entry lineup must be at least 3.28 ft (1 m).");
                }
            }

            if (Options.ExitStraightFt.HasValue)
            {
                Double ExitFt = Options.ExitStraightFt.Value;
                if (!Double.IsFinite(ExitFt) || (ExitFt < MIN_EXIT_FT))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(Options.ExitStraightFt),
                        "Exit straight must be zero or greater.");
                }
            }
        }

        /// <summary>
        /// Entry straight this run will draw, in feet.
        /// An explicit length wins. Otherwise an explicit <see cref="LineupMode.Join1m"/> is one metre.
        /// A profile value sits on the option without the explicit mark. Anything else is the equipment length.
        /// </summary>
        /// <param name="Options">Options after the preset, or the caller's object when the preset has not run.</param>
        /// <returns>Feet of straight before the blade drops.</returns>
        internal static Double EntryFeet
            (
            HaulBuilderOptions Options
            )
        {
            if (ExplicitFeet(Options.ProfileOptionWasSet(ProfileOptionMarks.EntryLineupFt), Options.EntryLineupFt, out Double Explicit))
            {
                return Explicit;
            }

            if (JoinFromMode(Options))
            {
                return JOIN_ENTRY_FT;
            }

            if (Options.EntryLineupFt.HasValue)
            {
                // The profile stored the straight and left the caller's mark clear.
                return Options.EntryLineupFt.Value;
            }

            return Options.EquipmentLengthFt;
        }

        /// <summary>
        /// Exit straight this run will draw, in feet.
        /// Same precedence as <see cref="EntryFeet"/>. <see cref="LineupMode.Join1m"/> is zero.
        /// </summary>
        /// <param name="Options">Options after the preset, or the caller's object when the preset has not run.</param>
        /// <returns>Feet of straight after the blade lifts.</returns>
        internal static Double ExitFeet
            (
            HaulBuilderOptions Options
            )
        {
            if (ExplicitFeet(Options.ProfileOptionWasSet(ProfileOptionMarks.ExitStraightFt), Options.ExitStraightFt, out Double Explicit))
            {
                return Explicit;
            }

            if (JoinFromMode(Options))
            {
                return MIN_EXIT_FT;
            }

            if (Options.ExitStraightFt.HasValue)
            {
                return Options.ExitStraightFt.Value;
            }

            return Options.EquipmentLengthFt;
        }

        /// <summary>
        /// Entry straight in metres. The one-metre join is exact, so a foot round-trip does not shorten it.
        /// </summary>
        /// <param name="Options">Options the run will read.</param>
        /// <returns>Metres of straight before the blade drops.</returns>
        internal static Double EntryMetres
            (
            HaulBuilderOptions Options
            )
        {
            return Metres(EntryFeet(Options));
        }

        /// <summary>
        /// Exit straight in metres.
        /// </summary>
        /// <param name="Options">Options the run will read.</param>
        /// <returns>Metres of straight after the blade lifts.</returns>
        internal static Double ExitMetres
            (
            HaulBuilderOptions Options
            )
        {
            return Metres(ExitFeet(Options));
        }

        /// <summary>
        /// Where the entry number came from. The trace prints this word.
        /// </summary>
        /// <param name="Options">Options after the preset.</param>
        /// <returns><c>explicit</c>, <c>profile</c>, or <c>equipment length</c>.</returns>
        internal static String EntrySource
            (
            HaulBuilderOptions Options
            )
        {
            return Source(
                Options.ProfileOptionWasSet(ProfileOptionMarks.EntryLineupFt),
                Options.EntryLineupFt,
                JoinFromMode(Options));
        }

        /// <summary>
        /// Where the exit number came from. The trace prints this word.
        /// </summary>
        /// <param name="Options">Options after the preset.</param>
        /// <returns><c>explicit</c>, <c>profile</c>, or <c>equipment length</c>.</returns>
        internal static String ExitSource
            (
            HaulBuilderOptions Options
            )
        {
            return Source(
                Options.ProfileOptionWasSet(ProfileOptionMarks.ExitStraightFt),
                Options.ExitStraightFt,
                JoinFromMode(Options));
        }

        /// <summary>
        /// True when the caller chose <see cref="LineupMode.Join1m"/> and did not type this length.
        /// The caller check is the caller's. A profile does not set the mode.
        /// </summary>
        /// <param name="Options">Options being resolved.</param>
        /// <returns>True when the mode supplies the short join.</returns>
        private static Boolean JoinFromMode
            (
            HaulBuilderOptions Options
            )
        {
            return Options.ProfileOptionWasSet(ProfileOptionMarks.LineupMode)
                && (Options.LineupMode == LineupMode.Join1m);
        }

        /// <summary>
        /// Reads a length the caller assigned. An assigned null is not a number: the equipment length applies.
        /// </summary>
        /// <param name="WasSet">True when the caller assigned the property.</param>
        /// <param name="Feet">The assigned value. Null when it was cleared or never stored.</param>
        /// <param name="Explicit">The caller's feet, when this returns true.</param>
        /// <returns>True when the caller supplied a number.</returns>
        private static Boolean ExplicitFeet
            (
            Boolean WasSet,
            Double? Feet,
            out Double Explicit
            )
        {
            if (WasSet && Feet.HasValue)
            {
                Explicit = Feet.Value;
                return true;
            }

            Explicit = 0.0;
            return false;
        }

        /// <summary>
        /// The trace word for one length.
        /// </summary>
        /// <param name="WasSet">True when the caller assigned the property.</param>
        /// <param name="Feet">Stored feet. A profile value is stored with the mark clear.</param>
        /// <param name="JoinMode">True when an explicit Join1m mode supplies this length.</param>
        /// <returns><c>explicit</c>, <c>profile</c>, or <c>equipment length</c>.</returns>
        private static String Source
            (
            Boolean WasSet,
            Double? Feet,
            Boolean JoinMode
            )
        {
            if (WasSet && Feet.HasValue)
            {
                return "explicit";
            }

            if (JoinMode)
            {
                return "explicit";
            }

            if (Feet.HasValue)
            {
                return "profile";
            }

            return "equipment length";
        }

        /// <summary>
        /// Feet to metres. A value that is one metre in feet becomes exactly one metre.
        /// </summary>
        /// <param name="Feet">Length in feet.</param>
        /// <returns>Metres.</returns>
        private static Double Metres
            (
            Double Feet
            )
        {
            if (Feet == JOIN_ENTRY_FT)
            {
                return JOIN_ENTRY_M;
            }

            Double Converted = Feet * Constants.FEET_TO_METERS;
            // A typed 1 m survives decimal formatting. 3.28 ft does not: that is the minimum, not the join.
            if (Math.Abs(Converted - JOIN_ENTRY_M) <= 1e-9)
            {
                return JOIN_ENTRY_M;
            }

            return Converted;
        }
    }
}

namespace HaulBuilder
{
    /// <summary>One straight run with the blade down, in one lane.</summary>
    /// <param name="Lane">Lane number.</param>
    /// <param name="From">Station where the blade drops.</param>
    /// <param name="To">Station where it lifts.</param>
    /// <param name="Direction">1 up the lane, -1 back down it.</param>
    /// <param name="Yards">Bank yards moved.</param>
    /// <param name="Work">The part of those yards that was outside the tolerance.</param>
    /// <param name="Worth">Carrying worth, in yard-metres.</param>
    /// <param name="Raised">True when most of the work is on a road or pad.</param>
    internal readonly record struct Run(Int32 Lane, Int32 From, Int32 To, Int32 Direction, Double Yards, Double Work, Double Worth, Boolean Raised)
    {
        public Double Length
        {
            get { return (Math.Abs(To - From) + 1) * FieldLanes.STATION; }
        }
    }

    /// <summary>One stretch of a run with the blade on the ground.</summary>
    /// <param name="From">First station.</param>
    /// <param name="To">Last station.</param>
    /// <param name="Yards">Bank yards moved.</param>
    internal readonly record struct Piece(Int32 From, Int32 To, Double Yards);

    /// <summary>One load: the runs that dig it, the runs that drop it, and the drives that join them.</summary>
    internal sealed class Haul
    {
        public required List<Run> Cuts { get; init; }

        public required List<Run> Fills { get; init; }

        /// <summary>
        /// Drives in the order they are made: to each cut, to each fill, then to each grading run back over the
        /// fills, last fill first. The first is empty when the job starts here. A turn-round beside the field edge
        /// can take two drives.
        /// </summary>
        public required List<Drive[]> Drives { get; init; }

        /// <summary>What each run really did, cuts first and then fills. Filled in when the haul is driven.</summary>
        public List<List<Piece>> Pieces { get; } = new List<List<Piece>>();

        public Double Yards
        {
            get { return Cuts.Sum(R => R.Yards); }
        }
    }
}

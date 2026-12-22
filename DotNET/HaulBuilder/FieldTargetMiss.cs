using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// Field cells off the road and pad that finished too far from the field design.
    /// The haul plan is still complete. This is a warning, not a failure.
    /// </summary>
    public sealed class FieldTargetMiss
    {
        /// <summary>
        /// Initializes a field-design warning.
        /// </summary>
        /// <param name="WorstColumn">Column of the cell with the largest absolute miss.</param>
        /// <param name="WorstRow">Row of the cell with the largest absolute miss.</param>
        /// <param name="WorstMm">Signed miss of that cell, in millimetres. Positive is above the field design.</param>
        /// <param name="AboveBcy">Bank volume still above the field design, in BCY.</param>
        /// <param name="BelowBcy">Bank volume still below the field design, in BCY. Compaction is included.</param>
        /// <param name="Cells">Failing cells. Null is stored as an empty list.</param>
        /// <param name="CheckedCellCount">Field cells the finish check scored.</param>
        public FieldTargetMiss
            (
            Int32 WorstColumn,
            Int32 WorstRow,
            Double WorstMm,
            Double AboveBcy,
            Double BelowBcy,
            IReadOnlyList<PanTargetMiss.Cell>? Cells,
            Int32 CheckedCellCount
            )
        {
            this.WorstColumn = WorstColumn;
            this.WorstRow = WorstRow;
            this.WorstMm = WorstMm;
            this.AboveBcy = AboveBcy;
            this.BelowBcy = BelowBcy;
            this.Cells = Cells ?? new List<PanTargetMiss.Cell>();
            this.CheckedCellCount = CheckedCellCount;
        }

        /// <summary>Gets how many field cells finished outside their tolerance.</summary>
        public Int32 CellCount
        {
            get
            {
                return Cells.Count;
            }
        }

        /// <summary>Gets how many field cells the finish check scored.</summary>
        public Int32 CheckedCellCount { get; }

        /// <summary>Gets the share of the scored field cells that missed, in percent.</summary>
        public Double CellPercent
        {
            get
            {
                return CheckedCellCount > 0 ? ((100.0 * CellCount) / CheckedCellCount) : 0.0;
            }
        }

        /// <summary>Gets the column of the cell with the largest absolute miss.</summary>
        public Int32 WorstColumn { get; }

        /// <summary>Gets the row of the cell with the largest absolute miss.</summary>
        public Int32 WorstRow { get; }

        /// <summary>
        /// Gets the signed miss of the worst cell, in millimetres.
        /// Positive means the finished ground is above the field design.
        /// </summary>
        public Double WorstMm { get; }

        /// <summary>
        /// Gets bank volume of failing cells that finished above the field design, in BCY.
        /// This is soil still to take away.
        /// </summary>
        public Double AboveBcy { get; }

        /// <summary>
        /// Gets bank volume of failing cells that finished below the field design, in BCY.
        /// Compaction is included.
        /// </summary>
        public Double BelowBcy { get; }

        /// <summary>Gets the failing cells.</summary>
        public IReadOnlyList<PanTargetMiss.Cell> Cells { get; }

        /// <summary>
        /// Formats the warning the run records. The plan is not failed.
        /// </summary>
        /// <returns>One line with the count, the worst cell, and the above and below totals.</returns>
        public String FormatMessage
            (
            )
        {
            // Positive is ground left high. The word tells the operator which way to correct the worst cell.
            String Side = WorstMm >= 0.0 ? "above" : "below";
            return String.Format(
                CultureInfo.InvariantCulture,
                "WARNING: {0} field cells ({1:F1}%) finish outside the tolerance and need manual work. Worst {2:F1} mm {3} the design at ({4}, {5}). Above {6:F1} BCY, below {7:F1} BCY.",
                CellCount,
                CellPercent,
                Math.Abs(WorstMm),
                Side,
                WorstColumn,
                WorstRow,
                AboveBcy,
                BelowBcy);
        }
    }
}

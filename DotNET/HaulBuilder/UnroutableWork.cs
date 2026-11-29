using System;
using System.Globalization;

namespace HaulBuilder
{
    /// <summary>
    /// One cut or fill cell that guidance could not drive, even after the route
    /// was returned to the leftover pool and packed again.
    /// </summary>
    public sealed class UnroutableWork
    {
        /// <summary>
        /// Initializes one unroutable cell.
        /// </summary>
        /// <param name="Kind">Cut or fill.</param>
        /// <param name="Cell">Grid cell.</param>
        /// <param name="DepthM">Depth in metres.</param>
        /// <param name="VolumeBcy">Bank volume in cubic yards.</param>
        /// <param name="Reason">
        /// One of unreachable under turning radius, outside field with LeaveField off, or other.
        /// </param>
        public UnroutableWork
            (
            HaulLaneBuilder.WorkKind Kind,
            (Int32 Bx, Int32 By) Cell,
            Double DepthM,
            Double VolumeBcy,
            String Reason
            )
        {
            this.Kind = Kind;
            this.Cell = Cell;
            this.DepthM = DepthM;
            this.VolumeBcy = VolumeBcy;
            this.Reason = Reason ?? RouteFailureReasons.OTHER;
        }

        /// <summary>Gets whether the cell is cut or fill.</summary>
        public HaulLaneBuilder.WorkKind Kind { get; }

        /// <summary>Gets the grid cell.</summary>
        public (Int32 Bx, Int32 By) Cell { get; }

        /// <summary>Gets the depth in metres.</summary>
        public Double DepthM { get; }

        /// <summary>Gets the bank volume in cubic yards.</summary>
        public Double VolumeBcy { get; }

        /// <summary>Gets the reported reason.</summary>
        public String Reason { get; }

        /// <summary>
        /// Gets the one-line report for this cell.
        /// </summary>
        public String Line
        {
            get
            {
                return String.Format(
                    CultureInfo.InvariantCulture,
                    "Unroutable {0} cell ({1},{2}) {3:F3} BCY: {4}",
                    Kind == HaulLaneBuilder.WorkKind.Cut ? "cut" : "fill",
                    Cell.Bx,
                    Cell.By,
                    VolumeBcy,
                    Reason);
            }
        }
    }
}

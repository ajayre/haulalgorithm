using System;

namespace HaulBuilder
{
    /// <summary>
    /// One cell the scraper does not haul. The finishing pass takes it to target.
    /// </summary>
    public sealed class FinishingCell
    {
        /// <summary>
        /// Initializes one finishing cell.
        /// </summary>
        /// <param name="Bx">Column index.</param>
        /// <param name="By">Row index.</param>
        /// <param name="Kind">Cut or fill.</param>
        /// <param name="DepthM">Depth handed over, in metres.</param>
        /// <param name="VolumeBcy">Bank volume of that depth.</param>
        public FinishingCell
            (
            Int32 Bx,
            Int32 By,
            HaulLaneBuilder.WorkKind Kind,
            Double DepthM,
            Double VolumeBcy
            )
        {
            this.Bx = Bx;
            this.By = By;
            this.Kind = Kind;
            this.DepthM = DepthM;
            this.VolumeBcy = VolumeBcy;
        }

        /// <summary>Gets the column index.</summary>
        public Int32 Bx { get; }

        /// <summary>Gets the row index.</summary>
        public Int32 By { get; }

        /// <summary>Gets whether the cell is cut or fill.</summary>
        public HaulLaneBuilder.WorkKind Kind { get; }

        /// <summary>Gets the depth handed to finishing, in metres.</summary>
        public Double DepthM { get; }

        /// <summary>Gets the bank volume handed to finishing.</summary>
        public Double VolumeBcy { get; }
    }
}

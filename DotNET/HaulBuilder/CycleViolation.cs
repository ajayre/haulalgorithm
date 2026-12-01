using System;

namespace HaulBuilder
{
    /// <summary>
    /// One published haul that is not a single load, haul, dump, and return,
    /// or whose cut volume does not match the dumped volume.
    /// </summary>
    public sealed class CycleViolation
    {
        /// <summary>
        /// Initializes one cycle violation.
        /// </summary>
        /// <param name="HaulNumber">1-based haul.</param>
        /// <param name="Warning">Plain description of the failure.</param>
        public CycleViolation
            (
            Int32 HaulNumber,
            String Warning
            )
        {
            this.HaulNumber = HaulNumber;
            this.Warning = Warning;
        }

        /// <summary>Gets the 1-based haul.</summary>
        public Int32 HaulNumber { get; }

        /// <summary>Gets the warning text.</summary>
        public String Warning { get; }
    }
}

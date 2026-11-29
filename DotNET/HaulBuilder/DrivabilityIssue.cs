using System;

namespace HaulBuilder
{
    /// <summary>
    /// One route whose guided path is tighter than the machine can turn,
    /// or whose segments do not meet heading-to-heading.
    /// </summary>
    public sealed class DrivabilityIssue
    {
        /// <summary>
        /// Initializes one drivability warning.
        /// </summary>
        /// <param name="RouteNumber">1-based route.</param>
        /// <param name="Warning">Plain description of the failure.</param>
        public DrivabilityIssue
            (
            Int32 RouteNumber,
            String Warning
            )
        {
            this.RouteNumber = RouteNumber;
            this.Warning = Warning;
        }

        /// <summary>Gets the 1-based route.</summary>
        public Int32 RouteNumber { get; }

        /// <summary>Gets the warning text.</summary>
        public String Warning { get; }
    }
}

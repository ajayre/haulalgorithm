using System.Threading;

namespace HaulBuilder
{
    /// <summary>
    /// Whether the haul run now executing on this thread may leave the field.
    /// The public choice is <see cref="HaulBuilderOptions.AllowLeaveField"/>.
    /// The engine pushes that choice for the run. Nested calls restore the previous permission.
    /// </summary>
    internal static class LeaveField
    {
        /// <summary>Permission for the haul run now executing on this thread.</summary>
        private static readonly AsyncLocal<Boolean?> Ambient =
            new AsyncLocal<Boolean?>();

        /// <summary>
        /// True when the active run allows equipment to leave the field.
        /// A run that never set the scope stays inside.
        /// </summary>
        internal static Boolean Allowed => Ambient.Value == true;

        /// <summary>
        /// Allows or forbids leaving the field until the returned scope is disposed.
        /// Nested calls restore the previous permission.
        /// </summary>
        /// <param name="Allow">True when this run may leave the field.</param>
        /// <returns>Scope that restores the previous permission.</returns>
        internal static IDisposable Push
            (
            Boolean Allow
            )
        {
            Boolean? Previous = Ambient.Value;
            Ambient.Value = Allow;
            return new Scope(Previous);
        }

        /// <summary>Restores the previous leave-field permission.</summary>
        private sealed class Scope : IDisposable
        {
            /// <summary>Permission to restore.</summary>
            private readonly Boolean? Previous;

            /// <summary>True after the first dispose.</summary>
            private Boolean Disposed;

            /// <summary>
            /// Initializes one restore scope.
            /// </summary>
            /// <param name="Previous">Permission that was active before this scope.</param>
            public Scope
                (
                Boolean? Previous
                )
            {
                this.Previous = Previous;
            }

            /// <summary>Restores the prior leave-field permission.</summary>
            public void Dispose
                (
                )
            {
                if (Disposed)
                {
                    return;
                }

                Ambient.Value = Previous;
                Disposed = true;
            }
        }
    }
}

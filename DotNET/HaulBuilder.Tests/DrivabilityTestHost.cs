using System.Runtime.CompilerServices;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Turns a guided path the machine cannot drive into a test failure.
    /// Designer leaves the flag clear and only warns.
    /// </summary>
    internal static class DrivabilityTestHost
    {
        /// <summary>
        /// Fails the run when a published route exceeds the turning radius, jumps heading,
        /// or is not one balanced load-haul-dump cycle.
        /// </summary>
        [ModuleInitializer]
        internal static void FailUndrivableRoutes()
        {
            DrivabilityCheck.ThrowOnViolation = true;
            CycleCheck.ThrowOnViolation = true;
        }
    }
}

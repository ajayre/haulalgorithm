using System.Runtime.CompilerServices;

namespace HaulBuilder.Tests
{
    /// <summary>
    /// Turns a published route that still holds soil into a test failure.
    /// Designer leaves the flag clear and only warns.
    /// </summary>
    internal static class RouteSoilBalanceTestHost
    {
        /// <summary>Fails the run when a published route does not empty its bowl.</summary>
        [ModuleInitializer]
        internal static void FailUnbalancedRoutes()
        {
            RouteSoilBalance.ThrowOnImbalance = true;
        }
    }
}

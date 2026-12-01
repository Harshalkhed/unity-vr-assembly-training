namespace VRAssemblySDK.Interfaces
{
    /// <summary>
    /// A component that holds per-attempt state and must be returned to its initial condition when the
    /// session is reset (occupancy counters, error tallies, attempt timers, a part being carried…).
    ///
    /// Register with <c>AssemblySessionManager.RegisterResettable</c>. The session calls every
    /// participant, in registration order, after sockets and parts have been restored and before the
    /// new session begins — isolating failures so one broken participant cannot leave the others stale.
    ///
    /// Implementations must be idempotent and must not start or advance the session.
    /// </summary>
    public interface ISessionResettable
    {
        /// <summary>Return per-attempt state to its initial condition.</summary>
        void ResetForSession();
    }
}

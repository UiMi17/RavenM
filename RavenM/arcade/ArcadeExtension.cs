namespace RavenM.Arcade
{
    /// <summary>
    /// Arcade multiplayer extension (lobby + host-authoritative meta-flow)
    /// </summary>
    public static class ArcadeExtension
    {
        public const string Name = "RavenM.Arcade";

        private static bool logged;

        /// <summary>
        /// Logs once that the Arcade extension namespace is present in this build
        /// </summary>
        public static void NotifyLoaded()
        {
            if (logged)
                return;

            logged = true;
            Plugin.logger?.LogInfo($"{Name}: Lobby + Phase 3 meta-flow loaded.");
        }
    }
}

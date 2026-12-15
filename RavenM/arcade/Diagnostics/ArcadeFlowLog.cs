using System;

namespace RavenM.Arcade
{
    /// <summary>
    /// Ordered Arcade meta-flow trace when Settings.arcadeFlowLog is on
    /// </summary>
    public static class ArcadeFlowLog
    {
        public static void Log(string message)
        {
            if (Settings.arcadeFlowLog == null || !Settings.arcadeFlowLog.Value)
                return;

            string role = "solo";
            if (LobbySystem.instance != null && LobbySystem.instance.InLobby)
                role = LobbySystem.instance.IsLobbyOwner ? "host" : "client";

            Plugin.logger?.LogInfo($"[ArcadeFlow][{role}] {message}");
        }

        public static void LogException(string context, Exception ex)
        {
            Plugin.logger?.LogWarning($"[ArcadeFlow] {context}: {ex.Message}");
        }
    }
}

using System;
using Ravenfield.Configuration;

namespace RavenM.Arcade
{
    /// <summary>
    /// Stamp GameModeParameters from host to guest for MissionStart
    /// </summary>
    public static class ArcadeGameModeStamp
    {
        public static void CaptureInto(ArcadeMetaSnapshot snap, GameModeParameters parameters)
        {
            if (snap == null)
                return;
            snap.HasGameMode = false;
            if (parameters == null)
                return;

            try
            {
                var info = parameters.gameMode;
                GameModeType type = GameModeType.Battle;
                if (info != null)
                    type = info.legacyType;

                snap.GameModeType = (int)type;
                snap.NightMode = parameters.nightMode;
                snap.PlayerHasAllWeapons = parameters.playerHasAllWeapons;

                snap.TeamCountBlue = SafeTeamCount(parameters, 0, 30);
                snap.TeamCountRed = SafeTeamCount(parameters, 1, 30);
                snap.ConquestArmiesBlue = SafeConfigInt(parameters, ConfigurationData.ID_CONQUEST_ARMIES_BLUE, 3);
                snap.ConquestArmiesRed = SafeConfigInt(parameters, ConfigurationData.ID_CONQUEST_ARMIES_RED, 3);
                snap.GameLength = SafeGameLength(parameters);

                snap.HasGameMode = true;
                Plugin.logger.LogInfo(
                    $"[ArcadeGameMode] capture type={type} night={snap.NightMode} " +
                    $"armies={snap.ConquestArmiesBlue}/{snap.ConquestArmiesRed}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeGameMode] Capture failed: {ex.Message}");
                snap.HasGameMode = false;
            }
        }

        public static GameModeParameters Rebuild(ArcadeMetaSnapshot snap)
        {
            if (snap == null || !snap.HasGameMode)
                return null;

            try
            {
                var type = (GameModeType)snap.GameModeType;
                var info = GameModeCompat.ResolveGameModeInfo(type);
                if (info == null)
                {
                    Plugin.logger.LogWarning($"[ArcadeGameMode] ResolveGameModeInfo failed type={type}");
                    return null;
                }

                var parameters = GameModeParameters.CreateForGameMode(info);
                parameters.nightMode = snap.NightMode;
                parameters.playerHasAllWeapons = snap.PlayerHasAllWeapons;

                if (parameters.configuration != null)
                {
                    parameters.configuration.SetInt(ConfigurationData.ID_TEAM_COUNT_BLUE, snap.TeamCountBlue);
                    parameters.configuration.SetInt(ConfigurationData.ID_TEAM_COUNT_RED, snap.TeamCountRed);
                    parameters.configuration.SetInt(ConfigurationData.ID_CONQUEST_ARMIES_BLUE, snap.ConquestArmiesBlue);
                    parameters.configuration.SetInt(ConfigurationData.ID_CONQUEST_ARMIES_RED, snap.ConquestArmiesRed);
                    if (snap.GameLength > 0)
                        parameters.configuration.SetInt(ConfigurationData.ID_GAME_LENGTH, snap.GameLength);
                }

                Plugin.logger.LogInfo(
                    $"[ArcadeGameMode] rebuilt type={type} night={snap.NightMode} " +
                    $"armies={snap.ConquestArmiesBlue}/{snap.ConquestArmiesRed}");
                return parameters;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeGameMode] Rebuild failed: {ex.Message}");
                return null;
            }
        }

        static int SafeTeamCount(GameModeParameters parameters, int team, int fallback)
        {
            try
            {
                if (team == 0)
                    return parameters.GetTeamCount0();
                return parameters.GetTeamCount1();
            }
            catch
            {
                string id = team == 0
                    ? ConfigurationData.ID_TEAM_COUNT_BLUE
                    : ConfigurationData.ID_TEAM_COUNT_RED;
                return SafeConfigInt(parameters, id, fallback);
            }
        }

        static int SafeGameLength(GameModeParameters parameters)
        {
            try
            {
                return parameters.GetGameLength();
            }
            catch
            {
                return SafeConfigInt(parameters, ConfigurationData.ID_GAME_LENGTH, 0);
            }
        }

        static int SafeConfigInt(GameModeParameters parameters, string id, int fallback)
        {
            try
            {
                if (parameters?.configuration != null && parameters.configuration.HasInt(id))
                    return parameters.configuration.GetInt(id);
            }
            catch { /* ignore */ }
            return fallback;
        }

        public static void Write(ProtocolWriter writer, ArcadeMetaSnapshot snap)
        {
            writer.Write(snap.HasGameMode);
            if (!snap.HasGameMode)
                return;
            writer.Write(snap.GameModeType);
            writer.Write(snap.NightMode);
            writer.Write(snap.PlayerHasAllWeapons);
            writer.Write(snap.TeamCountBlue);
            writer.Write(snap.TeamCountRed);
            writer.Write(snap.ConquestArmiesBlue);
            writer.Write(snap.ConquestArmiesRed);
            writer.Write(snap.GameLength);
        }

        public static void Read(ProtocolReader reader, ArcadeMetaSnapshot snap)
        {
            snap.HasGameMode = reader.ReadBoolean();
            if (!snap.HasGameMode)
                return;
            snap.GameModeType = reader.ReadInt32();
            snap.NightMode = reader.ReadBoolean();
            snap.PlayerHasAllWeapons = reader.ReadBoolean();
            snap.TeamCountBlue = reader.ReadInt32();
            snap.TeamCountRed = reader.ReadInt32();
            snap.ConquestArmiesBlue = reader.ReadInt32();
            snap.ConquestArmiesRed = reader.ReadInt32();
            snap.GameLength = reader.ReadInt32();
        }
    }
}

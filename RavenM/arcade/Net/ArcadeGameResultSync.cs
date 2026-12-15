using System;
using System.Collections.Generic;

namespace RavenM.Arcade
{
    /// <summary>
    /// Stamp GameResult from host to guest for the Combat Log
    /// </summary>
    public static class ArcadeGameResultSync
    {
        const int TeamBlue = 0;
        const int TeamRed = 1;

        static readonly string[] DetailKeys =
        {
            "TotalCapturePoints",
            "ControlledCapturePoints",
            "TotalPlayerKills",
            "TotalPlayerDeaths",
            "LongestKillstreak",
            "LongRangeKills",
            "CloseCombatKills",
            "ParachuteKills",
            "PrimaryWeaponKills",
            "SecondaryWeaponKills",
            "FriendlyFireKills",
            "GroundDestroyed",
            "NavalDestroyed",
            "AerialDestroyed",
            "TimesRagdolled",
            "TimesCommandedGrunts",
        };

        public static void CaptureInto(ArcadeMetaSnapshot snap)
        {
            if (snap == null)
                return;

            snap.HasCombatResult = false;
            var gr = GameManager.gameResult;
            if (gr == null || !gr.hasResult)
                return;

            try
            {
                snap.WinningTeam = gr.winningTeam;
                snap.BlueRemainingArmies = gr.GetRemainingCampaignArmies(TeamBlue);
                snap.RedRemainingArmies = gr.GetRemainingCampaignArmies(TeamRed);
                snap.BlueArmiesChange = gr.GetCampaignArmiesChange(TeamBlue);
                snap.RedArmiesChange = gr.GetCampaignArmiesChange(TeamRed);

                var keys = new List<string>();
                var values = new List<int>();
                var details = gr.resultDetails;
                if (details != null)
                {
                    foreach (var key in DetailKeys)
                    {
                        try
                        {
                            if (!details.HasInt(key))
                                continue;
                            keys.Add(key);
                            values.Add(details.GetInt(key));
                        }
                        catch { /* skip key */ }
                    }
                }

                snap.ResultDetailKeys = keys.ToArray();
                snap.ResultDetailValues = values.ToArray();
                snap.HasCombatResult = true;
                Plugin.logger.LogInfo(
                    $"[ArcadeGameResult] capture win={snap.WinningTeam} " +
                    $"kills={GetDetail(snap, "TotalPlayerKills")} goldKeys={keys.Count}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeGameResult] Capture failed: {ex.Message}");
                snap.HasCombatResult = false;
            }
        }

        public static void ApplyFrom(ArcadeMetaSnapshot snap)
        {
            if (snap == null || !snap.HasCombatResult)
                return;

            try
            {
                if (GameManager.gameResult == null)
                    GameManager.gameResult = new GameResult();
                if (GameManager.gameResultsTracker == null)
                    GameManager.gameResultsTracker = new GameResultsTracker();

                var gr = GameManager.gameResult;
                gr.SetStandardCampaignVictory(
                    snap.WinningTeam,
                    snap.BlueRemainingArmies,
                    snap.RedRemainingArmies);

                try
                {
                    gr.SetRemainingCampaignArmies(TeamBlue, snap.BlueRemainingArmies);
                    gr.SetRemainingCampaignArmies(TeamRed, snap.RedRemainingArmies);
                }
                catch { /* optional */ }

                var details = gr.resultDetails;
                if (details != null
                    && snap.ResultDetailKeys != null
                    && snap.ResultDetailValues != null)
                {
                    int n = Math.Min(snap.ResultDetailKeys.Length, snap.ResultDetailValues.Length);
                    for (int i = 0; i < n; i++)
                    {
                        string key = snap.ResultDetailKeys[i];
                        if (string.IsNullOrEmpty(key))
                            continue;
                        details.SetInt(key, snap.ResultDetailValues[i]);
                    }
                }

                Plugin.logger.LogInfo(
                    $"[ArcadeGameResult] applied win={snap.WinningTeam} kills={GetDetail(snap, "TotalPlayerKills")} " +
                    $"streak={GetDetail(snap, "LongestKillstreak")}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeGameResult] Apply failed: {ex.Message}");
            }
        }

        static int GetDetail(ArcadeMetaSnapshot snap, string key)
        {
            if (snap?.ResultDetailKeys == null || snap.ResultDetailValues == null)
                return -1;
            for (int i = 0; i < snap.ResultDetailKeys.Length && i < snap.ResultDetailValues.Length; i++)
            {
                if (snap.ResultDetailKeys[i] == key)
                    return snap.ResultDetailValues[i];
            }
            return -1;
        }

        public static void Write(ProtocolWriter writer, ArcadeMetaSnapshot snap)
        {
            writer.Write(snap.HasCombatResult);
            if (!snap.HasCombatResult)
                return;
            writer.Write(snap.WinningTeam);
            writer.Write(snap.BlueRemainingArmies);
            writer.Write(snap.RedRemainingArmies);
            writer.Write(snap.BlueArmiesChange);
            writer.Write(snap.RedArmiesChange);
            int n = snap.ResultDetailKeys?.Length ?? 0;
            if (snap.ResultDetailValues == null || snap.ResultDetailValues.Length < n)
                n = 0;
            writer.Write(n);
            for (int i = 0; i < n; i++)
            {
                writer.Write(snap.ResultDetailKeys[i] ?? "");
                writer.Write(snap.ResultDetailValues[i]);
            }
        }

        public static void Read(ProtocolReader reader, ArcadeMetaSnapshot snap)
        {
            snap.HasCombatResult = reader.ReadBoolean();
            if (!snap.HasCombatResult)
                return;
            snap.WinningTeam = reader.ReadInt32();
            snap.BlueRemainingArmies = reader.ReadInt32();
            snap.RedRemainingArmies = reader.ReadInt32();
            snap.BlueArmiesChange = reader.ReadInt32();
            snap.RedArmiesChange = reader.ReadInt32();
            int n = reader.ReadInt32();
            snap.ResultDetailKeys = new string[n];
            snap.ResultDetailValues = new int[n];
            for (int i = 0; i < n; i++)
            {
                snap.ResultDetailKeys[i] = reader.ReadString();
                snap.ResultDetailValues[i] = reader.ReadInt32();
            }
        }
    }
}

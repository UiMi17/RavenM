using HarmonyLib;
using Ravenfield.Campaign;
using Ravenfield.Trigger;

namespace RavenM.Arcade
{
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.StartLevel))]
    public class ArcadeStartLevelGatePatch
    {
        static bool Prefix(MapEntryData entry, GameModeParameters parameters)
        {
            bool isLobbyMap = ArcadeSession.IsLobbyMapEntry(entry);
            ArcadeFlowLog.Log($"StartLevel scene={entry?.sceneName} lobbyMap={isLobbyMap} campaignMP={ArcadeSession.IsCampaignMultiplayerActive()}");

            if (!ArcadeSession.IsCampaignMultiplayerActive())
                return true;

            if (isLobbyMap)
            {
                ArcadeSession.ClearPendingMission();
                return true;
            }

            var net = IngameNetManager.instance;
            if (net == null)
                return true;

            if (net.IsHost)
            {
                bool delivered = ArcadeMetaNet.SendMissionStart(entry, parameters);
                if (!delivered)
                    Plugin.logger.LogError($"[ArcadeMeta] Host StartLevel proceeding without confirmed peer delivery scene={entry?.sceneName}");
                return true;
            }

            if (ArcadeSession.ApplyingSnapshot && ArcadeSession.CanClientStartMission(entry))
            {
                ArcadeFlowLog.Log("Client StartLevel allowed (host signal)");
                ArcadeSession.ClearPendingMission();
                return true;
            }

            ArcadeFlowLog.Log($"Client blocked StartLevel scene={entry?.sceneName}");
            return false;
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ReturnToCampaignLobby))]
    public class ArcadeReturnToCampaignLobbyPatch
    {
        static void Prefix()
        {
            ArcadeFlowLog.Log($"ReturnToCampaignLobby playingCampaign={GameManager.IsPlayingCampaign()} inLobby={LobbySystem.instance?.InLobby}");
            ArcadeSession.ClearPendingMission();
            ArcadeSession.LastStartedMissionKey = "";

            var net = IngameNetManager.instance;
            if (net != null
                && net.IsHost
                && ArcadeSession.IsCampaignMultiplayerActive()
                && !ArcadeSession.ApplyingSnapshot)
            {
                ArcadeMetaNet.SendReturnToLobby();
            }
        }
    }

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.ReturnToMenu))]
    public class ArcadeReturnToMenuFlowPatch
    {
        static void Prefix()
        {
            ArcadeFlowLog.Log($"ReturnToMenu campaignLobby={ArcadeLobbyKeys.IsCampaignLobby()} metaActive={ArcadeSession.MetaSyncActive} hasCampaign={CampaignState.HasActiveCampaign()}");
        }
    }

    [HarmonyPatch(typeof(CampaignState), nameof(CampaignState.LoadLobbyScene))]
    public class ArcadeLoadLobbyScenePatch
    {
        static void Prefix()
        {
            ArcadeFlowLog.Log("CampaignState.LoadLobbyScene");
            ArcadeSessionLifetime.PrepareGuestLobbySceneLoad();
        }
    }

    [HarmonyPatch(typeof(CampaignState), nameof(CampaignState.LoadLobbySceneFirstTime))]
    public class ArcadeLoadLobbySceneFirstTimePatch
    {
        static void Prefix()
        {
            ArcadeFlowLog.Log("CampaignState.LoadLobbySceneFirstTime");
            if (ArcadeSession.HasSessionSeed)
                UnityEngine.Random.InitState(ArcadeSession.SessionSeed);
            ArcadeSessionLifetime.PrepareGuestLobbySceneLoad();
        }
    }

    [HarmonyPatch(typeof(CampaignState), nameof(CampaignState.SaveProgress))]
    public class ArcadeSaveProgressPatch
    {
        static void Postfix()
        {
            ArcadeFlowLog.Log("CampaignState.SaveProgress");
            ArcadeLobbyMetaPush.TryPush("SaveProgress");
        }
    }

    [HarmonyPatch(typeof(SaveData), nameof(SaveData.Flush))]
    public class ArcadeSaveDataFlushPatch
    {
        static void Prefix(SaveData __instance)
        {
            if (__instance != null && __instance.isDirty)
                ArcadeFlowLog.Log($"SaveData.Flush dirty path={__instance.path}");
        }

        static void Postfix(SaveData __instance)
        {
            ArcadeLobbyMetaPush.TryPush("Flush");
        }
    }

    static class ArcadeLobbyMetaPush
    {
        public static void TryPush(string reason)
        {
            if (!ArcadeSession.IsCampaignMultiplayerActive())
                return;
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            if (!ArcadeSession.MetaSyncActive || !CampaignState.HasActiveCampaign())
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;
            Plugin.logger.LogInfo($"[ArcadeMeta] Push on {reason}");
            ArcadeMetaNet.PushFullSnapshotNow();
        }
    }

    [HarmonyPatch(typeof(TriggerSend), nameof(TriggerSend.Send))]
    public class ArcadeTriggerSendFlowPatch
    {
        static void Prefix()
        {
            if (!ArcadeSession.IsCampaignMultiplayerActive())
                return;
            ArcadeFlowLog.Log($"TriggerSend host={IngameNetManager.instance?.IsHost}");
        }
    }
}

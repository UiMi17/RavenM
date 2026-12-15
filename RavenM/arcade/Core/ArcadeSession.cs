using System;
using Ravenfield.Campaign;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Host-authoritative Arcade meta-session state (seed, pending mission, apply guards)
    /// </summary>
    public static class ArcadeSession
    {
        /// <summary>v2 ReturnToLobby; v3 LobbyUiPhase; v4 GameResult + GameMode stamps</summary>
        public const int SnapshotVersion = 4;

        public const byte LobbyPhasePicker = 0;
        public const byte LobbyPhaseEquipment = 1;
        public const byte LobbyPhaseVehicle = 2;
        public const byte LobbyPhaseReinforcements = 3;
        public const byte LobbyPhaseShop = 4;
        public const byte LobbyPhaseMap = 5;

        public static int SessionSeed;
        public static bool HasSessionSeed;
        public static bool MetaSyncActive;
        public static bool ApplyingSnapshot;
        public static bool AllowLocalSaveMutations = true;
        /// <summary>Guest may run TriggerSend.Send while applying host lobby phase (cascade)</summary>
        public static bool AllowTriggerCascade;
        /// <summary>Guest may Call SetupShop during ArcadeShopSync.RebuildFromSave</summary>
        public static bool AllowHostUiRebuild;

        public static string PendingMapSceneName = "";
        public static ulong PendingMapWorkshopId;
        public static bool PendingMissionStart;

        public static string LastSnapshotFingerprint = "";
        public static float LastHostSendTime;
        /// <summary>Dedupe client mission StartLevel (sceneName#workshopId)</summary>
        public static string LastStartedMissionKey = "";

        /// <summary>Sticky host lobby UI phase (CategoryPicker / equipment / shop / …)</summary>
        public static byte LastLobbyUiPhase = LobbyPhasePicker;
        public static byte LastAppliedLobbyUiPhase = 255;
        /// <summary>Phase whose readiness gates last passed (retry Apply until this catches up)</summary>
        public static byte LastFullyAppliedLobbyUiPhase = 255;
        public static bool IntroFullyApplied;
        /// <summary>
        /// True only after host Pick* trigger stamped equipment/vehicle/reinforcements
        /// </summary>
        public static bool LobbyCategoryPicked;

        /// <summary>
        /// Guest: after ReturnToLobby until Combat Log finished (HasSeenCombatLog / picker / HasRolled)
        /// </summary>
        public static bool PostBattleResultsPending;

        public static void Reset()
        {
            SessionSeed = 0;
            HasSessionSeed = false;
            MetaSyncActive = false;
            ApplyingSnapshot = false;
            AllowLocalSaveMutations = true;
            AllowTriggerCascade = false;
            AllowHostUiRebuild = false;
            ClearPendingMission();
            LastSnapshotFingerprint = "";
            LastHostSendTime = 0f;
            LastStartedMissionKey = "";
            LastLobbyUiPhase = LobbyPhasePicker;
            LastAppliedLobbyUiPhase = 255;
            LastFullyAppliedLobbyUiPhase = 255;
            IntroFullyApplied = false;
            LobbyCategoryPicked = false;
            PostBattleResultsPending = false;
            ArcadeLobbyPhaseApply.ResetIntroTickState();
            ArcadeDropSync.Reset();
            ArcadeShopSync.Reset();
            ArcadeMapSync.Reset();
        }

        /// <summary>
        /// Clear PostBattleResultsPending once host/guest save shows Combat Log done or progress past it
        /// </summary>
        public static void TryClearPostBattlePending(SaveData save)
        {
            if (!PostBattleResultsPending)
                return;

            try
            {
                if (save != null)
                {
                    if (save.HasBool("HasRolled") && save.GetBool("HasRolled"))
                    {
                        PostBattleResultsPending = false;
                        Plugin.logger.LogInfo("[Arcade] PostBattleResultsPending cleared (HasRolled)");
                        return;
                    }
                    if (save.HasBool("HasSeenCombatLog") && save.GetBool("HasSeenCombatLog")
                        && !ArcadeLobbyPhaseApply.IsCombatLogUiActive())
                    {
                        PostBattleResultsPending = false;
                        Plugin.logger.LogInfo("[Arcade] PostBattleResultsPending cleared (HasSeenCombatLog + log inactive)");
                    }
                }
            }
            catch { /* ignore */ }
        }

        public static void SetLobbyUiPhase(byte phase, bool pushSnapshot)
        {
            if (phase == LastLobbyUiPhase && !pushSnapshot)
                return;
            LastLobbyUiPhase = phase;
            if (phase >= LobbyPhaseEquipment && phase <= LobbyPhaseReinforcements)
                LobbyCategoryPicked = true;
            else if (phase == LobbyPhasePicker || phase == LobbyPhaseShop || phase == LobbyPhaseMap)
                LobbyCategoryPicked = false;
            Plugin.logger.LogInfo($"[ArcadeLobbyPhase] host phase={phase} picked={LobbyCategoryPicked}");
            if (pushSnapshot && MetaSyncActive && IngameNetManager.instance != null && IngameNetManager.instance.IsHost)
                ArcadeMetaNet.PushFullSnapshotNow();
        }

        public static void SetSessionSeed(int seed, bool applyRandomInit)
        {
            SessionSeed = seed;
            HasSessionSeed = true;
            if (applyRandomInit)
            {
                UnityEngine.Random.InitState(seed);
                ArcadeFlowLog.Log($"Random.InitState({seed})");
            }
        }

        public static int EnsureHostSeed()
        {
            if (!HasSessionSeed)
                SetSessionSeed(Environment.TickCount ^ Guid.NewGuid().GetHashCode(), true);
            return SessionSeed;
        }

        public static void ClearPendingMission()
        {
            PendingMapSceneName = "";
            PendingMapWorkshopId = 0;
            PendingMissionStart = false;
        }

        public static void SetPendingMission(string sceneName, ulong workshopId, bool missionStart)
        {
            PendingMapSceneName = sceneName ?? "";
            PendingMapWorkshopId = workshopId;
            PendingMissionStart = missionStart;
        }

        public static bool IsLobbyMapEntry(MapEntryData entry)
        {
            if (entry == null || !CampaignState.HasActiveCampaign())
                return false;
            var lobby = CampaignState.GetActiveCampaign().lobbyScene;
            return lobby != null && entry.sceneName == lobby.sceneName;
        }

        public static bool CanClientStartMission(MapEntryData entry)
        {
            if (entry == null || !PendingMissionStart)
                return false;
            if (entry.sceneName != PendingMapSceneName)
                return false;
            return ArcadeMetaSnapshot.GetWorkshopId(entry) == PendingMapWorkshopId;
        }

        public static bool IsCampaignMultiplayerActive()
        {
            return LobbySystem.instance != null
                && LobbySystem.instance.InLobby
                && ArcadeLobbyKeys.IsCampaignLobby();
        }

        public static bool IsNonHostClient()
        {
            return IsCampaignMultiplayerActive()
                && LobbySystem.instance != null
                && !LobbySystem.instance.IsLobbyOwner;
        }

        /// <summary>
        /// Campaign meta authority: non-owners never mutate SaveData / drive local rolls
        /// </summary>
        public static bool ShouldBlockClientSaveMutation()
        {
            if (ApplyingSnapshot || AllowLocalSaveMutations)
                return false;
            return MetaSyncActive && IsNonHostClient();
        }

        public static bool ShouldBlockNonHostCampaignInput()
        {
            if (AllowTriggerCascade || ApplyingSnapshot)
                return false;
            return MetaSyncActive && IsNonHostClient();
        }

        /// <summary>
        /// CampaignState.IsInLobbyScene() NREs when lastMapEntry is null (mid-StartLevel)
        /// </summary>
        public static bool SafeIsInLobbyScene()
        {
            try
            {
                if (!CampaignState.HasActiveCampaign())
                    return false;
                if (GameManager.instance == null || GameManager.instance.lastMapEntry == null)
                    return false;
                var camp = CampaignState.GetActiveCampaign();
                if (camp == null || camp.lobbyScene == null || camp.lobbyScene.sceneName == null)
                    return false;
                return GameManager.instance.lastMapEntry.sceneName == camp.lobbyScene.sceneName;
            }
            catch
            {
                return false;
            }
        }
    }
}

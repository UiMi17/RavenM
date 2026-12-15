using System.Collections.Generic;
using Ravenfield.Campaign;
using Steamworks;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Keep Steam P2P alive across campaign lobby↔battle StartLevel cycles
    /// </summary>
    public static class ArcadeSessionLifetime
    {
        /// <summary>Player actor IDs use RandomGen from 13337; bots use BotIdGen below that</summary>
        public const int MinPlayerActorId = 13337;

        public static bool HasListenSocket()
        {
            var net = IngameNetManager.instance;
            return net != null && net.ServerSocket != HSteamListenSocket.Invalid;
        }

        /// <summary>
        /// Clear transient vehicle/projectile caches
        /// </summary>
        public static void SoftResetNetObjects()
        {
            var net = IngameNetManager.instance;
            if (net == null)
                return;

            net.BotIdGen = 0;
            net.ActorStateCache.Clear();
            net.OwnedVehicles.Clear();
            net.ClientVehicles.Clear();
            net.RemoteDeadVehicles.Clear();
            net.TargetVehicleStates.Clear();
            net.OwnedProjectiles.Clear();
            net.ClientProjectiles.Clear();
            net.ClientCanSpawnBot = false;
            net.MarkerPosition = Vector3.zero;

            RSPatch.RSPatch.OwnedObjects.Clear();
            RSPatch.RSPatch.ClientObjects.Clear();
            RSPatch.RSPatch.TargetGameObjectState.Clear();

            ArcadeFlowLog.Log("SoftResetNetObjects (sockets kept; map weapons/destructibles/SteamIDs preserved)");
        }

        public static void EnsureNetworkForCampaignScene()
        {
            var lobby = LobbySystem.instance;
            var net = IngameNetManager.instance;
            if (lobby == null || net == null || !lobby.LobbyDataReady)
                return;

            SoftResetNetObjects();
            ArcadeSession.MetaSyncActive = true;
            ArcadeSession.AllowLocalSaveMutations = lobby.IsLobbyOwner;

            if (lobby.IsLobbyOwner)
            {
                if (!HasListenSocket())
                {
                    ArcadeFlowLog.Log("OpenRelay (first campaign scene)");
                    net.OpenRelay();
                }
                else
                {
                    ArcadeFlowLog.Log("Reuse existing listen socket");
                    net.IsHost = true;
                }

                EnsureHostSelfConnection();
                ReclaimActors(hostMode: true);
            }
            else
            {
                net.IsClient = true;
                PurgeClientLocalAi();
                ReclaimActors(hostMode: false);
                if (!net.isConnectedToServer || net.C2SConnection == HSteamNetConnection.Invalid)
                {
                    ArcadeFlowLog.Log("Client reconnect for campaign scene");
                    net.StartAsClient(lobby.OwnerID);
                }
                else
                {
                    ArcadeFlowLog.Log("Client keep existing C2S connection");
                }

                ArcadeSession.AllowLocalSaveMutations = false;
                if (ArcadeSession.SafeIsInLobbyScene())
                    ArcadeMetaNet.FlushDeferredSnapshot();
                else
                    ArcadeFlowLog.Log("Skip FlushDeferred — not in lobby scene");
            }

            SteamMatchmaking.SetLobbyMemberData(lobby.ActualLobbyID, "ready", "yes");
        }

        public static void EnsureHostSelfConnection()
        {
            var net = IngameNetManager.instance;
            if (net == null)
                return;

            net.IsHost = true;
            net.IsClient = true;

            if (net.C2SConnection != HSteamNetConnection.Invalid && net.isConnectedToServer)
                return;

            Plugin.logger.LogInfo("[Arcade] Host ConnectP2P self (meta sync)");
            var iden = new SteamNetworkingIdentity
            {
                m_eType = ESteamNetworkingIdentityType.k_ESteamNetworkingIdentityType_SteamID,
            };
            iden.SetSteamID(SteamUser.GetSteamID());
            net.C2SConnection = SteamNetworkingSockets.ConnectP2P(ref iden, 0, 0, null);
        }

        public static void ActivateHostMetaAtCampaignStart()
        {
            ArcadeSession.MetaSyncActive = true;
            ArcadeSession.AllowLocalSaveMutations = true;
            EnsureHostSelfConnection();
        }

        public static void ActivateClientMetaAtCampaignStart()
        {
            ArcadeSession.MetaSyncActive = true;
            ArcadeSession.AllowLocalSaveMutations = false;
            ArcadeSession.LastStartedMissionKey = "";
            ResetLocalGameResult();

            var net = IngameNetManager.instance;
            var lobby = LobbySystem.instance;
            if (net == null || lobby == null)
                return;

            net.IsClient = true;
            if (!net.isConnectedToServer || net.C2SConnection == HSteamNetConnection.Invalid)
            {
                Plugin.logger.LogInfo("[Arcade] Client StartAsClient at campaign start");
                net.StartAsClient(lobby.OwnerID);
            }
        }

        public static void ResetLocalGameResult()
        {
            if (GameManager.gameResult != null)
                GameManager.gameResult.Reset();
            if (GameManager.gameResultsTracker != null)
                GameManager.gameResultsTracker.Reset();
        }

        /// <summary>
        /// Clear leftover GameResult and clamp Reinforcements before guest ArcadeLobby:Start
        /// </summary>
        public static void PrepareGuestLobbySceneLoad()
        {
            if (!ArcadeSession.IsCampaignMultiplayerActive())
                return;
            if (LobbySystem.instance == null || LobbySystem.instance.IsLobbyOwner)
                return;
            if (ArcadeSession.PostBattleResultsPending)
                return;

            ResetLocalGameResult();

            try
            {
                if (!CampaignState.HasActiveCampaign())
                    return;
                var save = CampaignState.GetSaveData();
                if (save == null)
                    return;

                bool prev = ArcadeSession.AllowLocalSaveMutations;
                ArcadeSession.AllowLocalSaveMutations = true;
                try
                {
                    if (!save.HasInteger("Reinforcements") || save.GetInteger("Reinforcements") <= 0)
                    {
                        save.StoreInteger("Reinforcements", 20);
                        Plugin.logger.LogInfo("[Arcade] Guest lobby prep: Reinforcements clamped to 20");
                    }
                    if (!save.HasInteger("CurrentGold"))
                    {
                        save.StoreInteger("CurrentGold", 5);
                        Plugin.logger.LogInfo("[Arcade] Guest lobby prep: CurrentGold set to 5");
                    }
                }
                finally
                {
                    ArcadeSession.AllowLocalSaveMutations = prev;
                }
            }
            catch (System.Exception ex)
            {
                Plugin.logger.LogWarning($"[Arcade] Guest lobby prep failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Destroy client-local AI that would steal host BotIdGen IDs on reclaim
        /// </summary>
        public static void PurgeClientLocalAi()
        {
            var player = ActorManager.instance != null ? ActorManager.instance.player : null;
            var toDestroy = new List<Actor>();

            foreach (var actor in Object.FindObjectsOfType<Actor>())
            {
                if (actor == null || actor == player)
                    continue;
                if (actor.controller is NetActorController)
                    continue;
                toDestroy.Add(actor);
            }

            foreach (var actor in toDestroy)
            {
                if (actor == null)
                    continue;
                Plugin.logger.LogInfo($"[Arcade] Purge client-local AI name={actor.name}");
                Object.Destroy(actor.gameObject);
            }

            if (toDestroy.Count > 0)
                ArcadeFlowLog.Log($"PurgeClientLocalAi destroyed={toDestroy.Count}");
        }

        /// <summary>
        /// Rebuild ClientActors/OwnedActors from scene actors
        /// </summary>
        public static void ReclaimActors(bool hostMode)
        {
            var net = IngameNetManager.instance;
            if (net == null)
                return;

            net.OwnedActors.Clear();
            net.ClientActors.Clear();

            var player = ActorManager.instance != null ? ActorManager.instance.player : null;
            int maxBotId = -1;

            foreach (var actor in Object.FindObjectsOfType<Actor>())
            {
                if (actor == null)
                    continue;

                bool isRemote = actor.controller is NetActorController;
                var tag = actor.GetComponent<GuidComponent>();
                int id;

                if (tag != null)
                {
                    id = tag.guid;
                }
                else if (actor == player)
                {
                    id = net.RandomGen.Next(MinPlayerActorId, int.MaxValue);
                    actor.gameObject.AddComponent<GuidComponent>().guid = id;
                }
                else if (hostMode && actor.aiControlled && !isRemote)
                {
                    id = net.BotIdGen++;
                    actor.gameObject.AddComponent<GuidComponent>().guid = id;
                }
                else if (!hostMode && actor.aiControlled && !isRemote)
                {
                    Plugin.logger.LogWarning($"[Arcade] Reclaim destroying untagged client AI name={actor.name}");
                    Object.Destroy(actor.gameObject);
                    continue;
                }
                else if (hostMode && !actor.aiControlled && actor != player)
                {
                    id = net.RandomGen.Next(MinPlayerActorId, int.MaxValue);
                    actor.gameObject.AddComponent<GuidComponent>().guid = id;
                }
                else
                {
                    continue;
                }

                if (net.ClientActors.ContainsKey(id))
                {
                    Plugin.logger.LogWarning($"[Arcade] ReclaimActors duplicate id={id} name={actor.name} — keeping first");
                    continue;
                }

                net.ClientActors[id] = actor;

                if (id < MinPlayerActorId && id > maxBotId)
                    maxBotId = id;

                if (hostMode)
                {
                    if (isRemote)
                        continue;
                    if (actor == player || actor.aiControlled)
                        net.OwnedActors.Add(id);
                }
                else if (actor == player)
                {
                    net.OwnedActors.Add(id);
                }
            }

            if (maxBotId >= net.BotIdGen)
                net.BotIdGen = maxBotId + 1;

            Plugin.logger.LogInfo($"[Arcade] ReclaimActors hostMode={hostMode} actors={net.ClientActors.Count} owned={net.OwnedActors.Count} botIdGen={net.BotIdGen}");
        }

        public static void OnLeftNetworkSession()
        {
            ArcadeSession.Reset();
            ArcadeLobbySync.ResetApplyCache();
            ArcadeLobbyUiGuard.Reset();
            ArcadeTriggerResolveLog.Reset();
        }
    }
}

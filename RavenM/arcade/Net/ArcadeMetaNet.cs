using System;
using System.IO;
using Ravenfield.Campaign;
using Steamworks;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Send/receive ArcadeMeta packets and apply host snapshots on clients
    /// </summary>
    public static class ArcadeMetaNet
    {
        const float HostSendInterval = 0.35f;
        const string ShouldUpdateValuesKey = "ShouldUpdateValues";

        static ArcadeMetaSnapshot deferredSnapshot;

        public static void TickHost()
        {
            if (!ArcadeSession.IsCampaignMultiplayerActive())
                return;
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            if (!ArcadeSession.MetaSyncActive || !CampaignState.HasActiveCampaign())
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            if (Time.time - ArcadeSession.LastHostSendTime < HostSendInterval)
                return;

            var snap = ArcadeMetaSnapshot.CaptureFromHost(false, null);
            var fp = snap.Fingerprint();
            if (fp == ArcadeSession.LastSnapshotFingerprint)
                return;

            Send(snap);
        }

        /// <summary>
        /// Broadcast mission start
        /// </summary>
        public static bool SendMissionStart(MapEntryData entry, GameModeParameters parameters = null)
        {
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return false;

            var snap = ArcadeMetaSnapshot.CaptureFromHost(true, entry);
            ArcadeGameModeStamp.CaptureInto(snap, parameters);
            bool ok = Send(snap);
            int peers = IngameNetManager.instance.ServerConnections.Count;
            Plugin.logger.LogInfo(
                $"[ArcadeMeta] Host mission start map={snap.MapSceneName} workshop={snap.MapWorkshopId} " +
                $"mode={(snap.HasGameMode ? ((GameModeType)snap.GameModeType).ToString() : "?")} peers={peers} ok={ok}");
            if (peers == 0)
                Plugin.logger.LogError("[ArcadeMeta] missionStart with zero ServerConnections — clients will not follow");
            return ok && peers > 0;
        }

        public static bool SendReturnToLobby()
        {
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return false;

            var snap = ArcadeMetaSnapshot.CaptureFromHost(false, null, returnToLobby: true);
            ArcadeGameResultSync.CaptureInto(snap);
            bool ok = Send(snap);
            Plugin.logger.LogInfo(
                $"[ArcadeMeta] Host ReturnToLobby peers={IngameNetManager.instance.ServerConnections.Count} " +
                $"combatResult={snap.HasCombatResult} ok={ok}");
            return ok;
        }

        public static bool Send(ArcadeMetaSnapshot snap)
        {
            if (snap == null || IngameNetManager.instance == null)
                return false;

            var net = IngameNetManager.instance;
            if (!net.IsHost)
            {
                Plugin.logger.LogWarning("[ArcadeMeta] Send skipped — not host");
                return false;
            }

            byte[] data = snap.ToBytes();
            bool ok = net.BroadcastPacketToServerConnections(data, PacketType.ArcadeMeta, Constants.k_nSteamNetworkingSend_Reliable);
            ArcadeSession.LastHostSendTime = Time.time;
            int peers = net.ServerConnections.Count;

            if (!ok)
            {
                Plugin.logger.LogWarning($"[ArcadeMeta] Broadcast failed bytes={data.Length} missionStart={snap.MissionStart} returnToLobby={snap.ReturnToLobby} peers={peers}");
                return false;
            }

            if (peers == 0)
            {
                Plugin.logger.LogInfo($"[ArcadeMeta] Deferred (no peers) bytes={data.Length} missionStart={snap.MissionStart} returnToLobby={snap.ReturnToLobby}");
                return true;
            }

            ArcadeSession.LastSnapshotFingerprint = snap.Fingerprint();
            string arrays = "";
            try
            {
                if (CampaignState.HasActiveCampaign())
                    arrays = " " + DescribeSaveArrays(CampaignState.GetSaveData());
            }
            catch { /* ignore */ }
            Plugin.logger.LogInfo(
                $"[ArcadeMeta] Sent bytes={data.Length} missionStart={snap.MissionStart} returnToLobby={snap.ReturnToLobby} " +
                $"phase={snap.LobbyUiPhase} saveXml={snap.SaveDataXml?.Length ?? 0} peers={peers}{arrays}");
            return true;
        }

        public static void PushFullSnapshotNow()
        {
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            if (!ArcadeSession.MetaSyncActive || !CampaignState.HasActiveCampaign())
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            ArcadeSession.LastSnapshotFingerprint = "";
            var snap = ArcadeMetaSnapshot.CaptureFromHost(false, null);
            Send(snap);
        }

        public static void FlushDeferredSnapshot()
        {
            if (deferredSnapshot == null)
                return;

            if (!CampaignState.HasActiveCampaign() || !ArcadeSession.SafeIsInLobbyScene())
            {
                Plugin.logger.LogInfo("[ArcadeMeta] FlushDeferred skipped — not in lobby (keeping sticky defer)");
                return;
            }

            var snap = deferredSnapshot;
            deferredSnapshot = null;
            Plugin.logger.LogInfo("[ArcadeMeta] Flushing deferred snapshot (lobby ready)");
            ApplyOnClient(snap);
        }

        /// <summary>
        /// Defer snap without dropping a pending missionStart / ReturnToLobby under later SaveData-only snaps
        /// </summary>
        static void DeferSnapshot(ArcadeMetaSnapshot snap, string reason)
        {
            if (deferredSnapshot != null
                && deferredSnapshot.MissionStart
                && !snap.MissionStart
                && !snap.ReturnToLobby)
            {
                if (!string.IsNullOrEmpty(snap.SaveDataXml))
                    deferredSnapshot.SaveDataXml = snap.SaveDataXml;
                if (snap.Seed != 0)
                    deferredSnapshot.Seed = snap.Seed;
                Plugin.logger.LogInfo($"[ArcadeMeta] Sticky defer — preserved missionStart ({reason})");
                return;
            }

            if (deferredSnapshot != null
                && deferredSnapshot.ReturnToLobby
                && !snap.ReturnToLobby
                && !snap.MissionStart)
            {
                if (!string.IsNullOrEmpty(snap.SaveDataXml))
                    deferredSnapshot.SaveDataXml = snap.SaveDataXml;
                if (snap.Seed != 0)
                    deferredSnapshot.Seed = snap.Seed;
                Plugin.logger.LogInfo($"[ArcadeMeta] Sticky defer — preserved ReturnToLobby ({reason})");
                return;
            }

            deferredSnapshot = snap;
            Plugin.logger.LogInfo($"[ArcadeMeta] Defer apply — {reason}");
        }

        public static void HandlePacket(ProtocolReader reader)
        {
            ArcadeMetaSnapshot snap;
            try
            {
                snap = ArcadeMetaSnapshot.Read(reader);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeMeta] decode failed: {ex.Message}");
                return;
            }

            if (IngameNetManager.instance != null && IngameNetManager.instance.IsHost)
                return;

            ApplyOnClient(snap);
        }

        public static void ApplyOnClient(ArcadeMetaSnapshot snap)
        {
            if (snap == null)
                return;

            Plugin.logger.LogInfo(
                $"[ArcadeMeta] Apply v={snap.Version} seed={snap.Seed} missionStart={snap.MissionStart} returnToLobby={snap.ReturnToLobby} map={snap.MapSceneName} phase={snap.LobbyUiPhase}");

            if (snap.Seed != 0)
                ArcadeSession.SetSessionSeed(snap.Seed, true);

            if (!CampaignState.HasActiveCampaign())
            {
                DeferSnapshot(snap, "no active campaign yet");
                return;
            }

            bool inLobby = ArcadeSession.SafeIsInLobbyScene();
            if (!inLobby && !snap.MissionStart && !snap.ReturnToLobby)
            {
                DeferSnapshot(snap, "not in lobby scene");
                return;
            }

            ArcadeSession.ApplyingSnapshot = true;
            ArcadeSession.AllowLocalSaveMutations = true;
            try
            {
                SaveData live = null;
                if (!string.IsNullOrEmpty(snap.SaveDataXml) && (inLobby || snap.MissionStart || snap.ReturnToLobby))
                {
                    var incoming = ArcadeMetaSnapshot.DeserializeSaveData(snap.SaveDataXml);
                    live = CampaignState.GetSaveData();
                    ArcadeMetaSnapshot.ApplySaveData(live, incoming);

                    if (snap.ReturnToLobby)
                    {
                        ArcadeSession.PostBattleResultsPending = true;
                        Plugin.logger.LogInfo(
                            $"[ArcadeMeta] Applied host SaveData (ReturnToLobby keep SUV pending=True) {DescribeSaveArrays(live)}");
                    }
                    else if (ArcadeSession.PostBattleResultsPending)
                    {
                        ArcadeSession.TryClearPostBattlePending(live);
                        Plugin.logger.LogInfo(
                            $"[ArcadeMeta] Applied host SaveData (post-battle keep SUV pending={ArcadeSession.PostBattleResultsPending}) {DescribeSaveArrays(live)}");
                    }
                    else
                    {
                        live.SetBool(ShouldUpdateValuesKey, false);
                        ArcadeSessionLifetime.ResetLocalGameResult();

                        int round = live.HasInteger("CurrentRound") ? live.GetInteger("CurrentRound") : 0;
                        if (round <= 1)
                            live.SetBool("HasSeenCombatLog", true);

                        Plugin.logger.LogInfo(
                            $"[ArcadeMeta] Applied host SaveData (ShouldUpdateValues=false round={round}) {DescribeSaveArrays(live)}");
                    }
                }

                if (inLobby && snap.Version >= 3)
                {
                    if (live == null)
                        live = CampaignState.GetSaveData();
                    ArcadeSession.TryClearPostBattlePending(live);
                    ArcadeLobbyPhaseApply.DismissEndOfRunUiIfSpurious(live);
                    ArcadeLobbyPhaseApply.Apply(snap.LobbyUiPhase, live);
                    ArcadeDropSync.TryApplyCarouselBrakeFromSave(live);
                    ArcadeDropSync.TryPlayHostDraw(live);
                    ArcadeDropSync.TryApplyVehicleUnlock(live);
                    ArcadeDropSync.TryApplyReinforcementRoll(live);
                    if (!ArcadeSession.PostBattleResultsPending)
                    {
                        ArcadeShopSync.RebuildFromSave(live);
                        ArcadeMapSync.RebuildFromSave(live);
                    }
                    ArcadeShopSync.RefreshGoldHud(live);
                }

                if (snap.MissionStart)
                {
                    ArcadeSession.LastLobbyUiPhase = ArcadeSession.LobbyPhasePicker;
                    ArcadeSession.LastAppliedLobbyUiPhase = 255;
                    ArcadeSession.LastFullyAppliedLobbyUiPhase = 255;
                }

                if (snap.ReturnToLobby)
                {
                    ArcadeGameResultSync.ApplyFrom(snap);

                    ArcadeSession.ClearPendingMission();
                    ArcadeSession.LastStartedMissionKey = "";
                    ArcadeSession.LastLobbyUiPhase = ArcadeSession.LobbyPhasePicker;
                    ArcadeSession.LobbyCategoryPicked = false;
                    ArcadeSession.LastAppliedLobbyUiPhase = 255;
                    ArcadeSession.LastFullyAppliedLobbyUiPhase = 255;
                    ArcadeSession.IntroFullyApplied = false;
                    ArcadeSession.PostBattleResultsPending = true;
                    ArcadeLobbyPhaseApply.ResetIntroTickState();
                    ArcadeDropSync.Reset();
                    ArcadeShopSync.Reset();
                    ArcadeMapSync.Reset();
                    ArcadeLobbyUiGuard.Reset();

                    if (!ArcadeSession.SafeIsInLobbyScene())
                    {
                        Plugin.logger.LogInfo("[ArcadeMeta] Client ReturnToCampaignLobby from host");
                        GameManager.ReturnToCampaignLobby();
                    }
                    else
                    {
                        Plugin.logger.LogInfo("[ArcadeMeta] ReturnToLobby — already in lobby scene");
                    }
                    return;
                }

                if (snap.MissionStart && !string.IsNullOrEmpty(snap.MapSceneName))
                {
                    string missionKey = $"{snap.MapSceneName}#{snap.MapWorkshopId}";
                    if (missionKey == ArcadeSession.LastStartedMissionKey)
                    {
                        Plugin.logger.LogInfo($"[ArcadeMeta] Skip duplicate missionStart {missionKey}");
                        return;
                    }

                    if (GameManager.instance != null
                        && GameManager.instance.lastMapEntry != null
                        && GameManager.instance.lastMapEntry.sceneName == snap.MapSceneName
                        && !ArcadeSession.SafeIsInLobbyScene())
                    {
                        Plugin.logger.LogInfo($"[ArcadeMeta] Skip missionStart — already in {snap.MapSceneName}");
                        ArcadeSession.LastStartedMissionKey = missionKey;
                        return;
                    }

                    ArcadeSession.SetPendingMission(snap.MapSceneName, snap.MapWorkshopId, true);
                    var map = ResolveMap(snap.MapSceneName, snap.MapWorkshopId);
                    if (map == null)
                    {
                        Plugin.logger.LogWarning($"[ArcadeMeta] client cannot resolve mission map {snap.MapSceneName}#{snap.MapWorkshopId}");
                        return;
                    }

                    ArcadeSession.LastStartedMissionKey = missionKey;
                    var modeParams = ArcadeGameModeStamp.Rebuild(snap);
                    Plugin.logger.LogInfo(
                        $"[ArcadeMeta] Client StartLevel from host: {map.sceneName} " +
                        $"mode={(modeParams != null ? modeParams.gameMode?.name : "default")}");
                    if (modeParams != null)
                        GameManager.StartLevel(map, modeParams);
                    else
                        GameManager.StartLevel(map);
                }
            }
            finally
            {
                ArcadeSession.ApplyingSnapshot = false;
                ArcadeSession.AllowLocalSaveMutations = false;
            }
        }

        /// <summary>
        /// Resolve a map by workshop id + file name (not first map in the mod)
        /// </summary>
        public static MapEntryData ResolveMapIdentity(ulong workshopId, string fileName, string rawSceneForLog = null)
        {
            string file = NormalizeMapFileName(fileName);
            if (string.IsNullOrEmpty(file))
                file = NormalizeMapFileName(rawSceneForLog);
            if (string.IsNullOrEmpty(file))
                return null;

            if (workshopId == 0)
            {
                string basename = Path.GetFileNameWithoutExtension(file);
                return GameManager.ResolveMapByName(basename, ModInformation.OfficialContent)
                    ?? GameManager.ResolveMapByName(file, ModInformation.OfficialContent)
                    ?? GameManager.ResolveMapByName(
                        ArcadeContentResolve.NormalizeMapSceneName(file), ModInformation.OfficialContent);
            }

            if (ModManager.instance == null)
                return null;

            foreach (var mod in ModManager.instance.GetActiveMods())
            {
                if (mod == null || mod.workshopItemId.m_PublishedFileId != workshopId)
                    continue;

                var byFile = FindMapInModByFileName(mod, file);
                if (byFile != null)
                    return byFile;
            }

            return null;
        }

        public static MapEntryData ResolveMap(string sceneName, ulong workshopId)
        {
            if (string.IsNullOrEmpty(sceneName))
                return null;

            string file = NormalizeMapFileName(sceneName);
            var byIdentity = ResolveMapIdentity(workshopId, file, sceneName);
            if (byIdentity != null)
                return byIdentity;

            string scene = ArcadeContentResolve.NormalizeMapSceneName(sceneName);

            if (workshopId == 0)
                return GameManager.ResolveMapByName(scene, ModInformation.OfficialContent)
                    ?? (!string.Equals(scene, sceneName, StringComparison.Ordinal)
                        ? GameManager.ResolveMapByName(sceneName, ModInformation.OfficialContent)
                        : null);

            if (ModManager.instance != null)
            {
                foreach (var mod in ModManager.instance.GetActiveMods())
                {
                    if (mod != null && mod.workshopItemId.m_PublishedFileId == workshopId)
                    {
                        var byMod = GameManager.ResolveMapByName(scene, mod)
                            ?? (!string.Equals(scene, sceneName, StringComparison.Ordinal)
                                ? GameManager.ResolveMapByName(sceneName, mod)
                                : null);
                        if (byMod != null)
                            return byMod;
                    }
                }
            }

            return null;
        }

        static string NormalizeMapFileName(string pathOrFile)
        {
            if (string.IsNullOrEmpty(pathOrFile))
                return null;
            try
            {
                string file = Path.GetFileName(pathOrFile.Trim());
                return string.IsNullOrEmpty(file) ? pathOrFile.Trim() : file;
            }
            catch
            {
                return pathOrFile.Trim();
            }
        }

        static MapEntryData FindMapInModByFileName(ModInformation mod, string fileName)
        {
            if (mod == null || string.IsNullOrEmpty(fileName))
                return null;

            if (mod.mapEntries != null)
            {
                foreach (var kv in mod.mapEntries)
                {
                    var map = kv.Value;
                    if (map == null || string.IsNullOrEmpty(map.sceneName))
                        continue;
                    if (MapFileNamesMatch(map.sceneName, fileName))
                        return map;
                }
            }

            string basename = Path.GetFileNameWithoutExtension(fileName);
            return GameManager.ResolveMapByName(basename, mod)
                ?? GameManager.ResolveMapByName(fileName, mod);
        }

        static bool MapFileNamesMatch(string sceneName, string fileName)
        {
            string a = NormalizeMapFileName(sceneName);
            string b = NormalizeMapFileName(fileName);
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
                return false;
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
                return true;
            try
            {
                return string.Equals(
                    Path.GetFileNameWithoutExtension(a),
                    Path.GetFileNameWithoutExtension(b),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        static string DescribeSaveArrays(SaveData save)
        {
            if (save == null)
                return "arrays=?";
            int unsaved = SafeLen(() => save.GetWeaponEntryArray("UnsavedWeapons"));
            int shopW = SafeLen(() => save.GetWeaponEntryArray("SavedShopWeapons"));
            int shopT = SafeLen(() => save.GetWeaponEntryArray("SavedShopTools"));
            int shopV = SafeLen(() => save.GetVehicleInfoArray("SavedShopVehicles"));
            int unlockedV = SafeLen(() => save.GetVehicleInfoArray("UnlockedVehicles"));
            int rolled = ArcadeMapSync.RolledMapCount(save);
            int unsavedReinf = -1;
            int gold = -1;
            try
            {
                if (save.HasInteger("UnsavedReinforcements"))
                    unsavedReinf = save.GetInteger("UnsavedReinforcements");
            }
            catch { /* ignore */ }
            try
            {
                if (save.HasInteger("CurrentGold"))
                    gold = save.GetInteger("CurrentGold");
            }
            catch { /* ignore */ }
            return $"unsaved={unsaved} unsavedReinf={unsavedReinf} unlockedV={unlockedV} " +
                   $"shopW={shopW} shopT={shopT} shopV={shopV} rolledMaps={rolled} gold={gold}";
        }

        static int SafeLen<T>(Func<T[]> getter)
        {
            try
            {
                var arr = getter();
                return arr?.Length ?? 0;
            }
            catch
            {
                return -1;
            }
        }
    }
}

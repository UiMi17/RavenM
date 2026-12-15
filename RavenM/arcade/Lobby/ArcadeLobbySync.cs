using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Ravenfield.Campaign;
using Ravenfield.Configuration;
using SimpleJSON;
using Steamworks;
using TMPro;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Campaign configuration over Steam lobby data
    /// </summary>
    public static class ArcadeLobbySync
    {
        static string lastAppliedFingerprint = "";
        static bool clientStartRequested;
        static float lastThrottleLogTime;
        static float lastClientTickLogTime;
        static int lastAppliedMenuPage = int.MinValue;

        struct ApplyResult
        {
            public bool Applied;
            public bool MapsComplete;
            public int MapExpected;
            public int MapResolved;
            public string Unresolved;
        }

        static void LogThrottled(string message)
        {
            if (Time.unscaledTime - lastThrottleLogTime < 1f)
                return;
            lastThrottleLogTime = Time.unscaledTime;
            Plugin.logger.LogInfo($"[ArcadeLobby] {message}");
        }

        public static void LogClientTick(string loaded, string started, int modsLeft, bool ingame)
        {
            if (Time.unscaledTime - lastClientTickLogTime < 1f)
                return;
            lastClientTickLogTime = Time.unscaledTime;
            Plugin.logger.LogInfo(
                $"[ArcadeLobby] client tick loaded={loaded} started={started} modsLeft={modsLeft} ingame={ingame} startRequested={clientStartRequested}");
        }

        public static void PublishFromCampaignMenu()
        {
            var menu = CampaignMenu.instance;
            if (menu == null || menu.chosenCampaign == null || LobbySystem.instance == null)
                return;

            var lobby = LobbySystem.instance;
            lobby.SetLobbyDataDedup(ArcadeLobbyKeys.LobbyMode, ArcadeLobbyKeys.ModeCampaign);
            lobby.SetLobbyDataDedup(ArcadeLobbyKeys.CampaignGuid, menu.chosenCampaign.guid ?? "");

            var mapParts = new List<string>();
            foreach (var map in menu.selectedMaps)
            {
                if (map == null)
                    continue;
                ulong workshopId = 0;
                if (map.sourceMod != null && !map.sourceMod.isOfficialContent)
                    workshopId = map.sourceMod.workshopItemId.m_PublishedFileId;
                string fileName = Path.GetFileName(map.sceneName ?? "");
                if (string.IsNullOrEmpty(fileName))
                    fileName = map.sceneName ?? "";
                mapParts.Add($"{fileName}#{workshopId}");
            }
            lobby.SetLobbyDataDedup(ArcadeLobbyKeys.MapPool, string.Join(",", mapParts.ToArray()));

            var configurationData = Traverse.Create(menu).Field("configurationData").GetValue<ConfigurationData>();
            var configJson = new JSONObject();
            if (configurationData != null && menu.chosenCampaign.configFields != null)
            {
                foreach (var field in menu.chosenCampaign.configFields.GetAllFields())
                {
                    if (field == null || field.GetFieldType() == GameModeConfigurationField.FieldType.Label)
                        continue;
                    try
                    {
                        configJson[field.id] = configurationData.SerializeField(field.id);
                    }
                    catch (Exception ex)
                    {
                        Plugin.logger.LogWarning($"[ArcadeLobby] skip config field {field.id}: {ex.Message}");
                    }
                }
            }
            lobby.SetLobbyDataDedup(ArcadeLobbyKeys.CampaignConfig, configJson.ToString());

            var gameConfigsDD = Traverse.Create(menu).Field("gameConfigsDD").GetValue<TMP_Dropdown>();
            if (gameConfigsDD != null && menu.chosenCampaign.configFields != null && menu.chosenCampaign.configFields.canChooseGameConfig)
                lobby.SetLobbyDataDedup(ArcadeLobbyKeys.GameConfig, gameConfigsDD.value.ToString());
            else
                lobby.SetLobbyDataDedup(ArcadeLobbyKeys.GameConfig, "");

            int page = ArcadeLobbyKeys.GetMenuPage();
            if (page >= 0)
                lobby.SetLobbyDataDedup(ArcadeLobbyKeys.CampaignMenuPage, page.ToString());
        }

        /// <summary>
        /// Apply lobby campaign data to the local CampaignMenu
        /// </summary>
        public static bool TryApplyToCampaignMenu()
        {
            return TryApplyInternal(out _);
        }

        static bool TryApplyInternal(out ApplyResult result)
        {
            result = default;
            if (LobbySystem.instance == null)
                return false;
            if (CampaignMenu.instance == null && !EnsureCampaignMenuVisible())
                return false;
            var menu = CampaignMenu.instance;
            if (menu == null)
                return false;

            var lobbyId = LobbySystem.instance.ActualLobbyID;
            string guid = SteamMatchmaking.GetLobbyData(lobbyId, ArcadeLobbyKeys.CampaignGuid);
            string mapPool = SteamMatchmaking.GetLobbyData(lobbyId, ArcadeLobbyKeys.MapPool);
            string configJson = SteamMatchmaking.GetLobbyData(lobbyId, ArcadeLobbyKeys.CampaignConfig);
            string gameConfig = SteamMatchmaking.GetLobbyData(lobbyId, ArcadeLobbyKeys.GameConfig);

            int mapPoolParts = 0;
            if (!string.IsNullOrEmpty(mapPool))
            {
                foreach (var p in mapPool.Split(','))
                {
                    if (!string.IsNullOrEmpty(p))
                        mapPoolParts++;
                }
            }

            string fingerprint = $"{guid}|{mapPool}|{configJson}|{gameConfig}";
            if (fingerprint == lastAppliedFingerprint
                && menu.chosenCampaign != null
                && menu.chosenCampaign.guid == guid)
            {
                result.Applied = true;
                result.MapsComplete = true;
                result.MapExpected = mapPoolParts;
                result.MapResolved = menu.selectedMaps != null ? menu.selectedMaps.Count : 0;
                TryApplyMenuPageFromLobby();
                return true;
            }

            if (fingerprint == lastAppliedFingerprint)
            {
                LogThrottled(
                    $"TryApply fingerprint stale chosen={(menu.chosenCampaign != null ? menu.chosenCampaign.guid : "null")} want={guid} — reapply");
                lastAppliedFingerprint = "";
            }

            if (string.IsNullOrEmpty(guid))
                return false;

            var campaign = FindCampaignByGuid(menu, guid);
            if (campaign == null)
            {
                int n = menu.campaigns != null ? menu.campaigns.Count : -1;
                LogThrottled($"TryApply guid not found locally: {guid} campaignsCount={n}");
                return false;
            }

            Plugin.logger.LogInfo($"[ArcadeLobby] TryApply begin guid={guid} mapPoolLen={mapPoolParts}");

            bool mapResolveIncomplete = false;
            int mapExpected = 0;
            int mapResolved = 0;
            var unresolved = new StringBuilder();

            LobbySystem.instance.isChangingList = true;
            try
            {
                if (menu.chosenCampaign == null || menu.chosenCampaign.guid != guid)
                    menu.SelectCampaign(campaign);

                if (menu.chosenCampaign == null || menu.chosenCampaign.guid != guid)
                {
                    LogThrottled(
                        $"TryApply SelectCampaign failed chosen={(menu.chosenCampaign != null ? menu.chosenCampaign.guid : "null")} want={guid}");
                    return false;
                }

                EnsureConfiguringUi(menu, forceRefresh: false, populateFields: false);

                menu.selectedMaps.Clear();
                if (!string.IsNullOrEmpty(mapPool))
                {
                    foreach (var part in mapPool.Split(','))
                    {
                        if (string.IsNullOrEmpty(part))
                            continue;
                        mapExpected++;
                        var bits = part.Split('#');
                        string fileOrScene = bits[0];
                        string fileName = Path.GetFileName(fileOrScene);
                        if (string.IsNullOrEmpty(fileName))
                            fileName = fileOrScene;
                        ulong workshopId = 0;
                        if (bits.Length > 1)
                            ulong.TryParse(bits[1], out workshopId);

                        string identity = $"{fileName}#{workshopId}";
                        var map = ArcadeMetaNet.ResolveMapIdentity(workshopId, fileName, fileOrScene)
                            ?? ResolveMap(fileOrScene, workshopId);
                        if (map == null)
                        {
                            mapResolveIncomplete = true;
                            if (unresolved.Length > 0)
                                unresolved.Append(',');
                            unresolved.Append(identity);
                            Plugin.logger.LogWarning(
                                $"[ArcadeLobby] ResolveMapIdentity failed id={identity} reason=workshopNotInActiveModsOrFileMissing");
                            continue;
                        }
                        mapResolved++;
                        if (!menu.selectedMaps.Contains(map))
                            menu.selectedMaps.Add(map);
                        else
                        {
                            Plugin.logger.LogWarning(
                                $"[ArcadeLobby] map pool collapsed duplicate id={identity} -> scene={map.sceneName}");
                        }
                    }

                    if (mapExpected > 0 && menu.selectedMaps.Count != mapExpected)
                    {
                        Plugin.logger.LogWarning(
                            $"[ArcadeLobby] map pool count mismatch expected={mapExpected} " +
                            $"selected={menu.selectedMaps.Count} resolved={mapResolved} unresolved={unresolved}");
                    }
                }

                var configurationData = Traverse.Create(menu).Field("configurationData").GetValue<ConfigurationData>();
                if (configurationData != null && !string.IsNullOrEmpty(configJson))
                {
                    var node = JSON.Parse(configJson);
                    if (node != null && node.IsObject)
                    {
                        foreach (var kv in node.AsObject)
                        {
                            string id = kv.Key;
                            string value = kv.Value != null ? kv.Value.Value : null;
                            if (string.IsNullOrEmpty(id) || value == null)
                                continue;
                            try
                            {
                                configurationData.Deserialize(id, value);
                            }
                            catch (Exception ex)
                            {
                                Plugin.logger.LogWarning($"[ArcadeLobby] failed to apply config {id}: {ex.Message}");
                            }
                        }
                    }
                }

                EnsureConfiguringUi(menu, forceRefresh: true, populateFields: true);

                var gameConfigsDD = Traverse.Create(menu).Field("gameConfigsDD").GetValue<TMP_Dropdown>();
                if (gameConfigsDD != null && int.TryParse(gameConfig, out int ddValue))
                {
                    if (ddValue >= 0 && ddValue < gameConfigsDD.options.Count)
                        gameConfigsDD.value = ddValue;
                }

                typeof(CampaignMenu).GetMethod("UpdateMapPoolInfo", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(menu, null);
            }
            finally
            {
                LobbySystem.instance.isChangingList = false;
            }

            if (menu.chosenCampaign == null || menu.chosenCampaign.guid != guid)
            {
                LogThrottled(
                    $"TryApply abort after apply chosen={(menu.chosenCampaign != null ? menu.chosenCampaign.guid : "null")} want={guid}");
                return false;
            }

            result.Applied = true;
            result.MapExpected = mapExpected;
            result.MapResolved = mapResolved;
            result.Unresolved = unresolved.ToString();
            result.MapsComplete = !mapResolveIncomplete;

            if (mapResolveIncomplete)
            {
                Plugin.logger.LogInfo(
                    $"[ArcadeLobby] TryApply partial maps={mapResolved}/{mapExpected} unresolved=[{result.Unresolved}]");
            }
            else
            {
                lastAppliedFingerprint = fingerprint;
                int minMaps = 0;
                try
                {
                    if (menu.chosenCampaign?.configFields != null)
                        minMaps = menu.chosenCampaign.configFields.minMapCount;
                }
                catch { /* soft */ }
                Plugin.logger.LogInfo($"[ArcadeLobby] TryApply ok maps={mapResolved} min={minMaps} chosen={menu.chosenCampaign?.guid}");
            }

            TryApplyMenuPageFromLobby();
            return true;
        }

        public static void TryApplyMenuPageFromLobby()
        {
            if (LobbySystem.instance == null || MainMenu.instance == null)
                return;
            if (LobbySystem.instance.IsLobbyOwner)
                return;

            if (SteamMatchmaking.GetLobbyData(LobbySystem.instance.ActualLobbyID, LobbySystem.HASH_LOBBYDATA_STARTED) == "yes")
                return;

            string pageStr = SteamMatchmaking.GetLobbyData(LobbySystem.instance.ActualLobbyID, ArcadeLobbyKeys.CampaignMenuPage);
            if (!int.TryParse(pageStr, out int page) || page < 0)
                return;

            if (page == lastAppliedMenuPage)
                return;

            int current = ArcadeLobbyKeys.GetMenuPage();
            if (current == page)
            {
                lastAppliedMenuPage = page;
                return;
            }

            if (page == MainMenu.PAGE_CAMPAIGN_MAP_PICKER || page == MainMenu.PAGE_CAMPAIGN_PICKER)
            {
                if (current != MainMenu.PAGE_CAMPAIGN || CampaignMenu.instance == null)
                {
                    LobbySystem.instance.isChangingList = true;
                    try
                    {
                        MainMenu.instance.OpenPageIndex(MainMenu.PAGE_CAMPAIGN);
                        lastAppliedMenuPage = MainMenu.PAGE_CAMPAIGN;
                        LogThrottled($"menu page stay on CAMPAIGN (host was {page}, was={current})");
                    }
                    finally
                    {
                        LobbySystem.instance.isChangingList = false;
                    }
                }
                else
                {
                    lastAppliedMenuPage = page;
                }
                return;
            }

            if (page != MainMenu.PAGE_CAMPAIGN)
                return;

            LobbySystem.instance.isChangingList = true;
            try
            {
                MainMenu.instance.OpenPageIndex(page);
                lastAppliedMenuPage = page;
                LogThrottled($"menu page follow hostPage={page} was={current}");
            }
            finally
            {
                LobbySystem.instance.isChangingList = false;
            }
        }

        /// <summary>
        /// Map-picker / picker pages leave CampaignMenu.instance null
        /// </summary>
        static bool EnsureCampaignMenuVisible()
        {
            if (CampaignMenu.instance != null)
                return true;
            if (MainMenu.instance == null)
                return false;

            LogThrottled($"EnsureCampaignMenuVisible opening PAGE_CAMPAIGN (was page={ArcadeLobbyKeys.GetMenuPage()})");
            LobbySystem.instance.isChangingList = true;
            try
            {
                MainMenu.instance.OpenPageIndex(MainMenu.PAGE_CAMPAIGN);
            }
            finally
            {
                LobbySystem.instance.isChangingList = false;
            }

            lastAppliedMenuPage = MainMenu.PAGE_CAMPAIGN;
            return CampaignMenu.instance != null;
        }

        public static void StartAsClient()
        {
            if (clientStartRequested)
            {
                LogThrottled("StartAsClient skip reason=clientStartRequested");
                return;
            }
            if (CampaignState.HasActiveCampaign())
            {
                LogThrottled("StartAsClient skip reason=HasActiveCampaign");
                return;
            }

            bool started = LobbySystem.instance != null
                && SteamMatchmaking.GetLobbyData(LobbySystem.instance.ActualLobbyID, LobbySystem.HASH_LOBBYDATA_STARTED) == "yes";

            if (!EnsureCampaignMenuVisible())
            {
                LogThrottled("StartAsClient skip reason=CampaignMenu.instance null after PAGE_CAMPAIGN");
                return;
            }

            if (started)
                lastAppliedFingerprint = "";

            bool applied = TryApplyInternal(out ApplyResult apply);
            var menu = CampaignMenu.instance;
            string lobbyGuid = SteamMatchmaking.GetLobbyData(LobbySystem.instance.ActualLobbyID, ArcadeLobbyKeys.CampaignGuid);
            string chosenGuid = menu?.chosenCampaign != null ? menu.chosenCampaign.guid : null;
            bool guidMismatch = !string.IsNullOrEmpty(lobbyGuid) && chosenGuid != lobbyGuid;

            if (started && menu != null && !string.IsNullOrEmpty(lobbyGuid)
                && (!applied || menu.chosenCampaign == null || guidMismatch))
            {
                var camp = FindCampaignByGuid(menu, lobbyGuid);
                if (camp != null)
                {
                    LobbySystem.instance.isChangingList = true;
                    try { menu.SelectCampaign(camp); }
                    finally { LobbySystem.instance.isChangingList = false; }
                    chosenGuid = menu.chosenCampaign != null ? menu.chosenCampaign.guid : null;
                    guidMismatch = chosenGuid != lobbyGuid;
                    Plugin.logger.LogInfo(
                        $"[ArcadeLobby] StartAsClient force SelectCampaign guid={lobbyGuid} chosen={chosenGuid} priorApplied={applied}");
                    if (!guidMismatch)
                        applied = true;
                }
            }

            if (!applied || menu == null || menu.chosenCampaign == null)
            {
                LogThrottled(
                    $"StartAsClient skip reason=applyFailed menuNull={menu == null} chosenNull={menu?.chosenCampaign == null} guid={lobbyGuid}");
                return;
            }

            if (string.IsNullOrEmpty(lobbyGuid) || menu.chosenCampaign.guid != lobbyGuid)
            {
                LogThrottled(
                    $"StartAsClient skip reason=guidMismatch chosen={menu.chosenCampaign.guid} want={lobbyGuid}");
                return;
            }

            if (!apply.MapsComplete && apply.MapExpected > 0)
            {
                if (!started)
                {
                    LogThrottled($"StartAsClient wait maps={apply.MapResolved}/{apply.MapExpected} unresolved=[{apply.Unresolved}]");
                    return;
                }
                Plugin.logger.LogInfo(
                    $"[ArcadeLobby] StartAsClient proceeding with incomplete maps={apply.MapResolved}/{apply.MapExpected} unresolved=[{apply.Unresolved}] (started=yes)");
            }

            LobbySystem.instance.ReadyToPlay = true;
            TryApplySessionSeedFromLobby();
            ArcadeSessionLifetime.ActivateClientMetaAtCampaignStart();
            Plugin.logger.LogInfo(
                $"[ArcadeLobby] StartAsClient invoking StartNewCampaign chosen={menu.chosenCampaign.guid} maps={menu.selectedMaps?.Count ?? 0} readyToPlay=true");

            try
            {
                menu.StartNewCampaign();
                if (CampaignState.HasActiveCampaign())
                {
                    clientStartRequested = true;
                    Plugin.logger.LogInfo("[ArcadeLobby] client StartNewCampaign ok");
                }
                else
                {
                    clientStartRequested = false;
                    LogThrottled("StartAsClient StartNewCampaign returned without active campaign (will retry)");
                }
            }
            catch (Exception ex)
            {
                clientStartRequested = false;
                Plugin.logger.LogError($"[ArcadeLobby] StartNewCampaign threw: {ex}");
            }
        }

        public static void ResetApplyCache()
        {
            lastAppliedFingerprint = "";
            clientStartRequested = false;
            lastAppliedMenuPage = int.MinValue;
        }

        public static void TryApplySessionSeedFromLobby()
        {
            if (LobbySystem.instance == null)
                return;
            string seedStr = SteamMatchmaking.GetLobbyData(LobbySystem.instance.ActualLobbyID, ArcadeLobbyKeys.SessionSeed);
            if (int.TryParse(seedStr, out int seed) && seed != 0)
                ArcadeSession.SetSessionSeed(seed, true);
        }

        static CustomCampaignInfo FindCampaignByGuid(CampaignMenu menu, string guid)
        {
            if (menu.campaigns == null)
                return null;
            foreach (var campaign in menu.campaigns)
            {
                if (campaign != null && campaign.guid == guid)
                    return campaign;
            }
            return null;
        }

        static MapEntryData ResolveMap(string sceneName, ulong workshopId)
        {
            return ArcadeMetaNet.ResolveMap(sceneName, workshopId);
        }

        static void EnsureConfiguringUi(CampaignMenu menu, bool forceRefresh, bool populateFields)
        {
            if (menu.chosenCampaign == null || !menu.chosenCampaign.configFields.HasAnyFields())
                return;

            bool alreadyConfiguring = CampaignMenu.isConfiguringCampaign;
            if (!alreadyConfiguring || forceRefresh)
            {
                CampaignMenu.isConfiguringCampaign = true;
                var t = Traverse.Create(menu);
                var selectedSaveText = t.Field("selectedSaveText").GetValue<TMP_Text>();
                if (selectedSaveText != null)
                    selectedSaveText.gameObject.SetActive(false);
                t.Field("mainButtonsContainer").GetValue<GameObject>()?.SetActive(false);
                t.Field("loadSaveButtonsContainer").GetValue<GameObject>()?.SetActive(false);
                t.Field("startNewButtonsContainer").GetValue<GameObject>()?.SetActive(true);

                var campName = t.Field("campName").GetValue<TMP_Text>();
                if (campName != null)
                    campName.text = "CONFIGURE GAME";
                var campDescription = t.Field("campDescription").GetValue<TMP_Text>();
                if (campDescription != null)
                    campDescription.text = "";
            }

            if (populateFields)
            {
                typeof(CampaignMenu).GetMethod("PopulateConfigFields", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(menu, null);
                typeof(CampaignMenu).GetMethod("UpdateMapPoolInfo", BindingFlags.Instance | BindingFlags.NonPublic)
                    ?.Invoke(menu, null);
            }
        }
    }
}

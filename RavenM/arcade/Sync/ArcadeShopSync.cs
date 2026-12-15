using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Lua;
using Lua.Wrapper;
using MoonSharp.Interpreter;
using Ravenfield.Campaign;
using Ravenfield.Mods.Data;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Rebuild guest ShopMenu from host SavedShop* via official SetupShop
    /// </summary>
    public static class ArcadeShopSync
    {
        const string SavedShopWeaponsKey = "SavedShopWeapons";
        const string SavedShopToolsKey = "SavedShopTools";
        const string SavedShopVehiclesKey = "SavedShopVehicles";

        static readonly AccessTools.FieldRef<ScriptedBehaviour, ScriptEngine> EngineRef =
            AccessTools.FieldRefAccess<ScriptedBehaviour, ScriptEngine>("engine");

        static string lastShopFingerprint = "";

        public static void Reset()
        {
            lastShopFingerprint = "";
        }

        /// <summary>True after a successful SetupShop fingerprint</summary>
        public static bool HasSuccessfulRebuild => !string.IsNullOrEmpty(lastShopFingerprint);

        public static bool HasSavedShop(SaveData save)
        {
            if (save == null)
                return false;
            try
            {
                var w = save.GetWeaponEntryArray(SavedShopWeaponsKey);
                var t = save.GetWeaponEntryArray(SavedShopToolsKey);
                var v = save.GetVehicleInfoArray(SavedShopVehiclesKey);
                return (w != null && w.Length > 0)
                    || (t != null && t.Length > 0)
                    || (v != null && v.Length > 0);
            }
            catch
            {
                return false;
            }
        }

        public static void RebuildFromSave(SaveData save)
        {
            if (save == null || !ArcadeSession.SafeIsInLobbyScene())
                return;
            if (!ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.PostBattleResultsPending)
                return;

            bool hasRolled = false;
            try
            {
                hasRolled = save.HasBool("HasRolled") && save.GetBool("HasRolled");
            }
            catch { /* ignore */ }
            if (!hasRolled)
            {
                RefreshGoldHud(save);
                return;
            }

            if (!IsShopPhaseActive())
            {
                RefreshGoldHud(save);
                return;
            }

            WeaponManager.WeaponEntry[] weapons = null;
            WeaponManager.WeaponEntry[] tools = null;
            VehicleInfo[] vehicles = null;

            try
            {
                weapons = save.GetWeaponEntryArray(SavedShopWeaponsKey);
                tools = save.GetWeaponEntryArray(SavedShopToolsKey);
                vehicles = save.GetVehicleInfoArray(SavedShopVehiclesKey);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] read SavedShop*: {ex.Message}");
                return;
            }

            int hostW = weapons?.Length ?? 0;
            int hostT = tools?.Length ?? 0;
            int hostV = vehicles?.Length ?? 0;
            weapons = ArcadeContentResolve.ResolveLiveWeapons(weapons, out int skipW);
            tools = ArcadeContentResolve.ResolveLiveWeapons(tools, out int skipT);
            vehicles = ArcadeContentResolve.ResolveLiveVehicles(vehicles, out int skipV);
            vehicles = ArcadeContentResolve.FilterSpawnableVehicles(vehicles, out int dropV);

            int wCount = weapons?.Length ?? 0;
            int tCount = tools?.Length ?? 0;
            int vCount = vehicles?.Length ?? 0;

            if (wCount == 0 && tCount == 0 && vCount == 0)
            {
                if (hostW + hostT + hostV > 0)
                {
                    Plugin.logger.LogInfo(
                        $"[ArcadeShopSync] live catalog empty hostW={hostW} hostT={hostT} hostV={hostV} " +
                        $"skipW={skipW} skipT={skipT} skipV={skipV} dropV={dropV} — defer");
                }
                RefreshGoldHud(save);
                return;
            }

            if (skipW + skipT + skipV + dropV > 0)
            {
                Plugin.logger.LogInfo(
                    $"[ArcadeShopSync] partial resolve host={hostW}/{hostT}/{hostV} " +
                    $"live={wCount}/{tCount}/{vCount} skipW={skipW} skipT={skipT} skipV={skipV} dropV={dropV}");
            }

            var shop = ArcadeLuaFind.FindByBehaviour("ShopMenu")
                ?? ArcadeLuaFind.FindWithMethod("SetupShop");
            if (shop == null)
            {
                var go = ArcadeLuaFind.FindGoByNameOrAlias("ShopMenu", "Shop Menu");
                if (go != null)
                    shop = go.GetComponent<ScriptedBehaviour>()
                        ?? go.GetComponentInChildren<ScriptedBehaviour>(true);
            }

            if (shop == null)
            {
                Plugin.logger.LogInfo("[ArcadeShopSync] ShopMenu ScriptedBehaviour not ready");
                return;
            }

            if (!ArcadeLuaFind.SafeHasMethod(shop, "SetupShop"))
            {
                Plugin.logger.LogWarning("[ArcadeShopSync] SetupShop missing");
                return;
            }

            try
            {
                ArcadeLuaFind.ActivateHierarchy(shop.gameObject);
                if (!shop.gameObject.activeSelf)
                    shop.gameObject.SetActive(true);

                var panel = ArcadeLuaFind.FindGoByNameOrAlias("CategoryPanel");
                if (panel != null)
                    panel.SetActive(false);

                RefreshArcadeUnlockPools();
                weapons = RebindWeaponsToTeamCatalog(weapons, tools: false);
                tools = RebindWeaponsToTeamCatalog(tools, tools: true);
                vehicles = RebindVehiclesToTeamCatalog(vehicles);
                wCount = weapons?.Length ?? 0;
                tCount = tools?.Length ?? 0;
                vCount = vehicles?.Length ?? 0;
                if (wCount + tCount + vCount == 0)
                {
                    Plugin.logger.LogInfo("[ArcadeShopSync] rebind emptied shop offers — defer");
                    return;
                }

                string fp = Fingerprint(save, weapons, tools, vehicles);
                if (fp == lastShopFingerprint)
                {
                    RefreshGoldHud(save);
                    return;
                }

                if (!PersistSavedShop(save, weapons, tools, vehicles))
                {
                    Plugin.logger.LogWarning("[ArcadeShopSync] PersistSavedShop failed — defer");
                    return;
                }

                int cleared = ClearScrollItemsImmediate(shop);
                ClearAvailableItemsUpvalue(shop);

                if (!PrimeShopSetupUpvalues(shop, weapons, tools, vehicles))
                {
                    Plugin.logger.LogWarning("[ArcadeShopSync] PrimeShopSetupUpvalues failed — defer");
                    return;
                }

                ArcadeSession.AllowHostUiRebuild = true;
                try
                {
                    shop.Call("SetupShop", Array.Empty<object>());
                    SyncShopItemLists(shop);
                    if (ArcadeLuaFind.SafeHasMethod(shop, "UpdatedGold"))
                        shop.Call("UpdatedGold", Array.Empty<object>());
                }
                finally
                {
                    ArcadeSession.AllowHostUiRebuild = false;
                }

                RefreshGoldHud(save);

                var scroll = ResolveScroll(shop);
                int childCount = scroll != null ? scroll.childCount : -1;
                if (scroll != null)
                {
                    scroll.gameObject.SetActive(true);
                    ArcadeLuaFind.ActivateHierarchy(scroll.gameObject);
                }

                try
                {
                    var cgGo = ArcadeLuaFind.ResolveNamedTarget(shop, "CanvasGroup");
                    var cg = cgGo != null
                        ? cgGo.GetComponent<CanvasGroup>()
                        : shop.GetComponentInChildren<CanvasGroup>(true);
                    if (cg != null)
                        cg.alpha = 1f;
                    var fade = cg != null ? cg.GetComponent<FadeableCanvasGroup>() : null;
                    if (fade != null)
                        fade.FadeIn(0.25f);
                }
                catch { /* best-effort */ }

                int expected = wCount + tCount + vCount;
                if (childCount >= 0 && childCount < expected)
                {
                    lastShopFingerprint = "";
                    Plugin.logger.LogWarning(
                        $"[ArcadeShopSync] scroll children={childCount} expected>={expected} — retry");
                    return;
                }

                lastShopFingerprint = fp;
                ArcadeSession.LastLobbyUiPhase = ArcadeSession.LobbyPhaseShop;
                ArcadeSession.LastAppliedLobbyUiPhase = ArcadeSession.LobbyPhaseShop;
                ArcadeSession.LastFullyAppliedLobbyUiPhase = ArcadeSession.LobbyPhaseShop;

                string sample = "";
                if (weapons != null)
                {
                    for (int i = 0; i < weapons.Length && i < 3; i++)
                        if (weapons[i] != null)
                            sample += (sample.Length > 0 ? "," : "") + weapons[i].name;
                }
                Plugin.logger.LogInfo(
                    $"[ArcadeShopSync] RebuildFromSave via SetupShop weapons={wCount} tools={tCount} vehicles={vCount} " +
                    $"cleared={cleared} scrollKids={childCount} sample=[{sample}] go={shop.gameObject.name}");
            }
            catch (Exception ex)
            {
                ArcadeSession.AllowHostUiRebuild = false;
                lastShopFingerprint = "";
                Plugin.logger.LogWarning($"[ArcadeShopSync] Rebuild failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Prime SetupShop/SpawnItem locals with TeamInfo catalog refs
        /// </summary>
        static bool PrimeShopSetupUpvalues(
            ScriptedBehaviour shop,
            WeaponManager.WeaponEntry[] weapons,
            WeaponManager.WeaponEntry[] tools,
            VehicleInfo[] vehicles)
        {
            try
            {
                var lobbySb = ArcadeLuaFind.FindByBehaviour("ArcadeLobby")
                    ?? ArcadeLuaFind.FindWithMethod("SetAvailableEquipment");
                if (lobbySb == null)
                {
                    var lobbyGo = ArcadeLuaFind.FindGoByNameOrAlias("ArcadeLobbyLua", "ArcadeLobby");
                    if (lobbyGo != null)
                        lobbySb = lobbyGo.GetComponent<ScriptedBehaviour>();
                }

                object arcadeMgr = null;
                if (lobbySb != null)
                {
                    try
                    {
                        DynValue lobbySelf = lobbySb.GetSelf();
                        if (lobbySelf != null && !lobbySelf.IsNil())
                            arcadeMgr = lobbySelf;
                    }
                    catch { /* ignore */ }
                    if (arcadeMgr == null)
                        arcadeMgr = lobbySb;
                }

                DataContainer dataContainer = null;
                if (shop.gameObject != null)
                {
                    dataContainer = shop.gameObject.GetComponent<DataContainer>()
                        ?? shop.gameObject.GetComponentInChildren<DataContainer>(true);
                }

                if (!ArcadeContentResolve.TryCreateLuaWeaponTable(shop, weapons ?? Array.Empty<WeaponManager.WeaponEntry>(), out object wArg)
                    || !ArcadeContentResolve.TryCreateLuaWeaponTable(shop, tools ?? Array.Empty<WeaponManager.WeaponEntry>(), out object tArg)
                    || !ArcadeContentResolve.TryCreateLuaVehicleTable(shop, vehicles ?? Array.Empty<VehicleInfo>(), out object vArg))
                {
                    Plugin.logger.LogWarning("[ArcadeShopSync] Lua table build for savedShop* failed");
                    return false;
                }

                string[] methods = { "SetupShop", "SpawnItem", "RerollShop", "UpdatedGold", "BuyItem", "SelectItem" };
                foreach (var m in methods)
                {
                    if (!ArcadeLuaFind.SafeHasMethod(shop, m))
                        continue;
                    if (arcadeMgr != null)
                        ArcadeLuaFind.SetMethodUpvalue(shop, m, "arcadeManager", arcadeMgr);
                    if (dataContainer != null)
                        ArcadeLuaFind.SetMethodUpvalue(shop, m, "dataContainer", dataContainer);
                }

                bool okW = ArcadeLuaFind.SetMethodUpvalue(shop, "SetupShop", "savedShopWeapons", wArg);
                bool okT = ArcadeLuaFind.SetMethodUpvalue(shop, "SetupShop", "savedShopTools", tArg);
                bool okV = ArcadeLuaFind.SetMethodUpvalue(shop, "SetupShop", "savedShopVehicles", vArg);
                ArcadeLuaFind.SetMethodUpvalue(shop, "RerollShop", "savedShopWeapons", wArg);
                ArcadeLuaFind.SetMethodUpvalue(shop, "RerollShop", "savedShopTools", tArg);
                ArcadeLuaFind.SetMethodUpvalue(shop, "RerollShop", "savedShopVehicles", vArg);

                var prefabParent = ArcadeLuaFind.ResolveNamedTarget(shop, "PrefabParent");
                if (prefabParent != null)
                    ArcadeLuaFind.SetMethodUpvalue(shop, "SetupShop", "prefabParent", prefabParent.transform);

                Plugin.logger.LogInfo(
                    $"[ArcadeShopSync] primed SetupShop upvalues w={okW} t={okT} v={okV} " +
                    $"arcadeMgr={arcadeMgr != null} dc={dataContainer != null}");
                return okW && okT && okV && arcadeMgr != null;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] PrimeShopSetupUpvalues: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Persist live shop offers into Campaign.saveData for ShopMenu:Start
        /// </summary>
        static bool PersistSavedShop(
            SaveData save,
            WeaponManager.WeaponEntry[] weapons,
            WeaponManager.WeaponEntry[] tools,
            VehicleInfo[] vehicles)
        {
            if (save == null)
                return false;

            bool prev = ArcadeSession.AllowLocalSaveMutations;
            ArcadeSession.AllowLocalSaveMutations = true;
            try
            {
                save.StoreWeaponEntryArray(
                    SavedShopWeaponsKey, weapons ?? Array.Empty<WeaponManager.WeaponEntry>());
                save.StoreWeaponEntryArray(
                    SavedShopToolsKey, tools ?? Array.Empty<WeaponManager.WeaponEntry>());
                save.StoreVehicleInfoArray(
                    SavedShopVehiclesKey, vehicles ?? Array.Empty<VehicleInfo>());
                return true;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] PersistSavedShop: {ex.Message}");
                return false;
            }
            finally
            {
                ArcadeSession.AllowLocalSaveMutations = prev;
            }
        }

        static bool IsShopPhaseActive()
        {
            byte phase = ArcadeSession.LastLobbyUiPhase;
            byte applied = ArcadeSession.LastAppliedLobbyUiPhase;

            if (phase == ArcadeSession.LobbyPhaseMap || applied == ArcadeSession.LobbyPhaseMap)
            {
                if (!HasSuccessfulRebuild)
                {
                    try
                    {
                        var save = CampaignState.HasActiveCampaign()
                            ? CampaignState.GetSaveData()
                            : null;
                        if (HasSavedShop(save)
                            && save != null
                            && save.HasBool("HasRolled") && save.GetBool("HasRolled")
                            && !(save.HasBool("HasShopped") && save.GetBool("HasShopped")))
                            return true;
                    }
                    catch { /* ignore */ }
                }
                return false;
            }

            if (phase == ArcadeSession.LobbyPhaseShop || applied == ArcadeSession.LobbyPhaseShop)
                return true;

            var go = ArcadeLuaFind.FindGoByNameOrAlias("ShopMenu", "Shop Menu");
            try
            {
                return go != null && go.activeInHierarchy;
            }
            catch
            {
                return false;
            }
        }

        static readonly string[] ShopMethodsWithItemList =
        {
            "SetupShop",
            "UpdatedGold",
            "RerollShop",
            "BuyItem",
            "SelectItem",
            "TrySelect",
        };

        static void ClearAvailableItemsUpvalue(ScriptedBehaviour shop)
        {
            try
            {
                var engine = EngineRef(shop);
                object empty = engine != null
                    ? (object)engine.CreateTable(Array.Empty<DynValue>())
                    : new object[0];
                foreach (var method in ShopMethodsWithItemList)
                {
                    if (!ArcadeLuaFind.SafeHasMethod(shop, method))
                        continue;
                    ArcadeLuaFind.SetMethodUpvalue(shop, method, "availableItems", empty);
                    ArcadeLuaFind.SetMethodUpvalue(shop, method, "rolledEntries", empty);
                    ArcadeLuaFind.SetMethodUpvalue(shop, method, "selectedItem", null);
                }
            }
            catch { /* best-effort */ }
        }

        static void SyncShopItemLists(ScriptedBehaviour shop)
        {
            try
            {
                int n = ArcadeLuaFind.SyncMethodUpvalue(
                    shop, "SetupShop", "availableItems", ShopMethodsWithItemList);
                ArcadeLuaFind.SyncMethodUpvalue(
                    shop, "SetupShop", "rolledEntries", ShopMethodsWithItemList);
                ArcadeLuaFind.SyncMethodUpvalue(
                    shop, "SetupShop", "selectedItem", ShopMethodsWithItemList);
                if (n > 0)
                    Plugin.logger.LogInfo($"[ArcadeShopSync] synced availableItems → {n} methods");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] SyncShopItemLists: {ex.Message}");
            }
        }

        static Transform ResolveScroll(ScriptedBehaviour shop)
        {
            var named = ArcadeLuaFind.ResolveNamedTarget(shop, "ScrollContainer");
            if (named != null)
                return named.transform;

            foreach (var t in shop.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && string.Equals(t.name, "ScrollContainer", StringComparison.OrdinalIgnoreCase))
                    return t;
            }
            return null;
        }

        static int ClearScrollItemsImmediate(ScriptedBehaviour shop)
        {
            var scroll = ResolveScroll(shop);
            if (scroll == null)
                return 0;

            int cleared = 0;
            for (int i = scroll.childCount - 1; i >= 0; i--)
            {
                var child = scroll.GetChild(i);
                if (child == null)
                    continue;
                UnityEngine.Object.DestroyImmediate(child.gameObject);
                cleared++;
            }
            return cleared;
        }

        public static void RefreshGoldHud(SaveData save)
        {
            if (save == null || !ArcadeSession.IsNonHostClient())
                return;

            int gold = 0;
            try
            {
                if (save.HasInteger("CurrentGold"))
                    gold = save.GetInteger("CurrentGold");
            }
            catch
            {
                return;
            }

            try
            {
                var counter = ArcadeLuaFind.FindByBehaviour("GoldCounter")
                    ?? ArcadeLuaFind.FindWithMethod("SetGoldText");
                if (counter == null || !ArcadeLuaFind.SafeHasMethod(counter, "SetGoldText"))
                    return;

                ArcadeSession.AllowHostUiRebuild = true;
                try
                {
                    counter.Call("SetGoldText", new object[] { gold });
                }
                finally
                {
                    ArcadeSession.AllowHostUiRebuild = false;
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] RefreshGoldHud: {ex.Message}");
            }
        }

        static void RefreshArcadeUnlockPools()
        {
            try
            {
                var lobby = ArcadeLuaFind.FindByBehaviour("ArcadeLobby")
                    ?? ArcadeLuaFind.FindWithMethod("SetAvailableEquipment");
                if (lobby == null)
                    return;

                ArcadeSession.AllowHostUiRebuild = true;
                try
                {
                    if (ArcadeLuaFind.SafeHasMethod(lobby, "SetAvailableEquipment"))
                        lobby.Call("SetAvailableEquipment", Array.Empty<object>());
                    if (ArcadeLuaFind.SafeHasMethod(lobby, "SetAvaiableVehicles"))
                        lobby.Call("SetAvaiableVehicles", Array.Empty<object>());
                }
                finally
                {
                    ArcadeSession.AllowHostUiRebuild = false;
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] RefreshArcadeUnlockPools: {ex.Message}");
            }
        }

        /// <summary>
        /// Rebind shop weapon entries to TeamInfo catalog instances
        /// </summary>
        static WeaponManager.WeaponEntry[] RebindWeaponsToTeamCatalog(
            WeaponManager.WeaponEntry[] entries, bool tools)
        {
            if (entries == null || entries.Length == 0)
                return entries ?? Array.Empty<WeaponManager.WeaponEntry>();

            var byName = BuildTeamWeaponCatalog();
            if (byName.Count == 0)
                return entries;

            var result = new WeaponManager.WeaponEntry[entries.Length];
            int rebound = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                if (e == null)
                    continue;
                string key = NormalizeName(e.name);
                if (!string.IsNullOrEmpty(key) && byName.TryGetValue(key, out var live) && live != null)
                {
                    result[i] = live;
                    rebound++;
                }
                else
                {
                    result[i] = e;
                }
            }
            Plugin.logger.LogInfo(
                $"[ArcadeShopSync] rebind {(tools ? "tools" : "weapons")} {rebound}/{entries.Length} → TeamInfo catalog");
            return result;
        }

        static VehicleInfo[] RebindVehiclesToTeamCatalog(VehicleInfo[] entries)
        {
            if (entries == null || entries.Length == 0)
                return entries ?? Array.Empty<VehicleInfo>();

            var byName = BuildTeamVehicleCatalog();
            if (byName.Count == 0)
                return entries;

            var result = new VehicleInfo[entries.Length];
            int rebound = 0;
            for (int i = 0; i < entries.Length; i++)
            {
                var e = entries[i];
                if (e == null)
                    continue;
                string key = NormalizeName(e.name);
                if (!string.IsNullOrEmpty(key) && byName.TryGetValue(key, out var live) && live != null)
                {
                    result[i] = live;
                    rebound++;
                }
                else
                {
                    result[i] = ArcadeContentResolve.ResolveLiveVehicleInfo(e) ?? e;
                }
            }
            Plugin.logger.LogInfo(
                $"[ArcadeShopSync] rebind vehicles {rebound}/{entries.Length} → TeamInfo catalog");
            return result;
        }

        static Dictionary<string, WeaponManager.WeaponEntry> BuildTeamWeaponCatalog()
        {
            var map = new Dictionary<string, WeaponManager.WeaponEntry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var team = GetBlueTeamInfo();
                if (team == null)
                    return map;
                foreach (RarityTier tier in new[] { RarityTier.Common, RarityTier.Uncommon, RarityTier.Rare })
                {
                    WeaponManager.WeaponEntry[] list = null;
                    try { list = WTeamInfo.GetWeapons(team, tier); }
                    catch { continue; }
                    if (list == null)
                        continue;
                    foreach (var w in list)
                    {
                        if (w == null || string.IsNullOrEmpty(w.name))
                            continue;
                        string key = NormalizeName(w.name);
                        if (!map.ContainsKey(key))
                            map[key] = w;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] BuildTeamWeaponCatalog: {ex.Message}");
            }
            return map;
        }

        static Dictionary<string, VehicleInfo> BuildTeamVehicleCatalog()
        {
            var map = new Dictionary<string, VehicleInfo>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var team = GetBlueTeamInfo();
                if (team == null)
                    return map;
                IEnumerable<VehicleInfo> all = null;
                try { all = team.AllVehicles(); }
                catch { return map; }
                if (all == null)
                    return map;
                foreach (var v in all)
                {
                    if (v == null || string.IsNullOrEmpty(v.name))
                        continue;
                    string key = NormalizeName(v.name);
                    if (!map.ContainsKey(key))
                        map[key] = v;
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeShopSync] BuildTeamVehicleCatalog: {ex.Message}");
            }
            return map;
        }

        static TeamInfo GetBlueTeamInfo()
        {
            try
            {
                var gic = WCampaign.GetUserGameInfo();
                if (gic?.team == null || gic.team.Length == 0)
                    return null;
                return gic.team[0];
            }
            catch
            {
                return null;
            }
        }

        static string NormalizeName(string name)
        {
            return string.IsNullOrEmpty(name) ? "" : name.Trim();
        }

        static string Fingerprint(
            SaveData save,
            WeaponManager.WeaponEntry[] weapons,
            WeaponManager.WeaponEntry[] tools,
            VehicleInfo[] vehicles)
        {
            var sb = new StringBuilder();
            if (weapons != null)
                foreach (var e in weapons)
                    if (e != null) sb.Append('W').Append(e.name).Append('|');
            if (tools != null)
                foreach (var e in tools)
                    if (e != null) sb.Append('T').Append(e.name).Append('|');
            if (vehicles != null)
                foreach (var v in vehicles)
                    if (v != null) sb.Append('V').Append(v.name ?? v.ToString()).Append('|');

            try
            {
                int gold = save != null && save.HasInteger("CurrentGold") ? save.GetInteger("CurrentGold") : -1;
                sb.Append("G").Append(gold).Append('|');
                var unlockedW = save?.GetWeaponEntryArray("UnlockedWeapons");
                if (unlockedW != null)
                    foreach (var e in unlockedW)
                        if (e != null) sb.Append('U').Append(e.name).Append('|');
                var unlockedV = save?.GetVehicleInfoArray("UnlockedVehicles");
                if (unlockedV != null)
                    foreach (var v in unlockedV)
                        if (v != null) sb.Append('O').Append(v.name ?? v.ToString()).Append('|');
            }
            catch { /* best-effort */ }

            return sb.ToString();
        }
    }
}

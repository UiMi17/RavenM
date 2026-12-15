using System;
using System.IO;
using Lua;
using Ravenfield.Campaign;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Rebuild guest PICK YOUR BATTLE panels from host RolledMaps
    /// </summary>
    public static class ArcadeMapSync
    {
        const string RolledMapsKey = "RolledMaps";

        static string lastMapFingerprint = "";

        public static void Reset()
        {
            lastMapFingerprint = "";
        }

        public static bool HasRolledMaps(SaveData save)
        {
            if (save == null)
                return false;
            try
            {
                if (TryGetRolledReference(save, 0, out _) && TryGetRolledReference(save, 1, out _))
                    return true;
                var maps = save.GetMapEntryArray(RolledMapsKey);
                return maps != null && maps.Length >= 2;
            }
            catch
            {
                return false;
            }
        }

        public static int RolledMapCount(SaveData save)
        {
            if (save == null)
                return 0;
            try
            {
                int n = 0;
                while (TryGetRolledReference(save, n, out _))
                    n++;
                if (n > 0)
                    return n;
                return save.GetMapEntryArray(RolledMapsKey)?.Length ?? 0;
            }
            catch
            {
                return -1;
            }
        }

        public static void RebuildFromSave(SaveData save)
        {
            if (save == null || !ArcadeSession.SafeIsInLobbyScene())
                return;
            if (!ArcadeSession.IsNonHostClient())
                return;

            var mapOne = ResolveRolledSlot(save, 0, out string idOne);
            var mapTwo = ResolveRolledSlot(save, 1, out string idTwo);
            if (mapOne == null || mapTwo == null)
            {
                Plugin.logger.LogWarning(
                    $"[ArcadeMapSync] unresolved RolledMaps one={idOne ?? "?"} two={idTwo ?? "?"}");
                return;
            }

            string fp = $"{idOne}|{idTwo}";
            if (fp == lastMapFingerprint)
                return;

            var picker = ArcadeLuaFind.FindByBehaviour("MapPicker")
                ?? ArcadeLuaFind.FindWithMethod("SetupVars");
            if (picker == null)
            {
                Plugin.logger.LogInfo("[ArcadeMapSync] MapPicker not ready");
                return;
            }

            try
            {
                ArcadeLuaFind.ActivateHierarchy(picker.gameObject);
                if (!picker.gameObject.activeSelf)
                    picker.gameObject.SetActive(true);

                var leftGo = ArcadeLuaFind.ResolveNamedTarget(picker, "Left");
                var rightGo = ArcadeLuaFind.ResolveNamedTarget(picker, "Right");
                var left = leftGo != null
                    ? leftGo.GetComponent<ScriptedBehaviour>()
                    : null;
                var right = rightGo != null
                    ? rightGo.GetComponent<ScriptedBehaviour>()
                    : null;

                if (left == null || right == null
                    || !ArcadeLuaFind.SafeHasMethod(left, "Setup")
                    || !ArcadeLuaFind.SafeHasMethod(right, "Setup"))
                {
                    Plugin.logger.LogWarning("[ArcadeMapSync] Left/Right MapPanelStyle Setup missing");
                    return;
                }

                ArcadeSession.AllowHostUiRebuild = true;
                try
                {
                    left.Call("Setup", new object[] { mapOne });
                    right.Call("Setup", new object[] { mapTwo });
                }
                finally
                {
                    ArcadeSession.AllowHostUiRebuild = false;
                }

                lastMapFingerprint = fp;
                ArcadeSession.LastLobbyUiPhase = ArcadeSession.LobbyPhaseMap;
                ArcadeSession.LastAppliedLobbyUiPhase = ArcadeSession.LobbyPhaseMap;
                ArcadeSession.LastFullyAppliedLobbyUiPhase = ArcadeSession.LobbyPhaseMap;

                string nameOne = SafeMapName(mapOne);
                string nameTwo = SafeMapName(mapTwo);
                Plugin.logger.LogInfo(
                    $"[ArcadeMapSync] RebuildFromSave id={idOne}->{nameOne} scene={mapOne.sceneName}; " +
                    $"id={idTwo}->{nameTwo} scene={mapTwo.sceneName}");
            }
            catch (Exception ex)
            {
                ArcadeSession.AllowHostUiRebuild = false;
                lastMapFingerprint = "";
                Plugin.logger.LogWarning($"[ArcadeMapSync] Rebuild failed: {ex.Message}");
            }
        }

        static MapEntryData ResolveRolledSlot(SaveData save, int index, out string identity)
        {
            identity = null;
            if (TryGetRolledReference(save, index, out var mapRef))
            {
                identity = $"{mapRef.fileName}#{mapRef.sourceWorkshopId}";
                var resolved = ArcadeMetaNet.ResolveMapIdentity(
                    mapRef.sourceWorkshopId, mapRef.fileName, mapRef.fileName);
                if (resolved != null)
                    return resolved;
                Plugin.logger.LogWarning(
                    $"[ArcadeMapSync] ResolveMapIdentity failed slot={index} id={identity}");
            }

            try
            {
                var rolled = save.GetMapEntryArray(RolledMapsKey);
                if (rolled == null || index < 0 || index >= rolled.Length || rolled[index] == null)
                    return null;
                var entry = rolled[index];
                ulong workshop = 0;
                try { workshop = ArcadeMetaSnapshot.GetWorkshopId(entry); }
                catch { /* ignore */ }
                string file = Path.GetFileName(entry.sceneName ?? "");
                identity = $"{file}#{workshop}";
                return ArcadeMetaNet.ResolveMapIdentity(workshop, file, entry.sceneName)
                    ?? ArcadeMetaNet.ResolveMap(entry.sceneName, workshop);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeMapSync] ResolveRolledSlot[{index}]: {ex.Message}");
                return null;
            }
        }

        static bool TryGetRolledReference(SaveData save, int index, out SerializableMapReference mapRef)
        {
            mapRef = default;
            if (save?.maps == null)
                return false;
            string key = RolledMapsKey + index;
            try
            {
                if (!save.maps.TryGetValue(key, out mapRef))
                    return false;
                return !string.IsNullOrEmpty(mapRef.fileName) || mapRef.sourceWorkshopId != 0;
            }
            catch
            {
                mapRef = default;
                return false;
            }
        }

        static string SafeMapName(MapEntryData map)
        {
            try { return map?.GetName() ?? "?"; }
            catch { return map?.sceneName ?? "?"; }
        }
    }
}

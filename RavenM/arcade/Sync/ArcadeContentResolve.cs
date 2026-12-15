using System;
using System.Collections.Generic;
using HarmonyLib;
using Lua;
using Lua.Wrapper;
using MoonSharp.Interpreter;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Rebind SaveData weapons and vehicles to live catalog instances
    /// </summary>
    public static class ArcadeContentResolve
    {
        static readonly AccessTools.FieldRef<ScriptedBehaviour, ScriptEngine> EngineRef =
            AccessTools.FieldRefAccess<ScriptedBehaviour, ScriptEngine>("engine");

        public static WeaponManager.WeaponEntry ResolveLiveWeaponEntry(WeaponManager.WeaponEntry entry)
        {
            if (entry == null)
                return null;

            try
            {
                if (WeaponManager.instance != null && WeaponManager.instance.allWeapons != null)
                {
                    foreach (var w in WeaponManager.instance.allWeapons)
                    {
                        if (w == null)
                            continue;
                        if (ReferenceEquals(w, entry))
                            return w;
                        if (WeaponNamesMatch(w, entry))
                            return w;
                    }
                }

                if (IngameNetManager.instance != null && IngameNetManager.instance.MapWeapons != null)
                {
                    foreach (var w in IngameNetManager.instance.MapWeapons)
                    {
                        if (w == null)
                            continue;
                        if (ReferenceEquals(w, entry))
                            return w;
                        if (WeaponNamesMatch(w, entry))
                            return w;
                    }
                }

                if (!string.IsNullOrEmpty(entry.name))
                {
                    var byHash = NetActorController.GetWeaponEntryByHash(entry.name.GetHashCode());
                    if (byHash != null)
                        return byHash;
                    if (entry.nameHash != 0)
                    {
                        byHash = NetActorController.GetWeaponEntryByHash(entry.nameHash);
                        if (byHash != null)
                            return byHash;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeContentResolve] weapon '{entry.name}': {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Resolve a VehicleInfo against the live TeamInfo / prefab catalog
        /// </summary>
        public static VehicleInfo ResolveLiveVehicleInfo(VehicleInfo entry)
        {
            if (entry == null)
                return null;

            try
            {
                var live = FindInTeamVehicles(entry);
                if (live != null)
                    return live;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeContentResolve] vehicle team scan '{entry.name}': {ex.Message}");
            }

            if (entry.prefab != null)
            {
                try
                {
                    var byPrefab = VehicleInfo.GetFromPrefab(entry.prefab);
                    if (byPrefab != null)
                        return byPrefab;
                }
                catch (Exception ex)
                {
                    Plugin.logger.LogWarning($"[ArcadeContentResolve] vehicle prefab '{entry.name}': {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(entry.name))
            {
                if (entry.sourceMod != null)
                {
                    try
                    {
                        var byMod = VehicleInfo.GetByName(entry.name, entry.sourceMod);
                        if (byMod != null)
                            return byMod;
                    }
                    catch (Exception ex)
                    {
                        Plugin.logger.LogInfo(
                            $"[ArcadeContentResolve] GetByName '{entry.name}': {ex.Message}");
                    }
                }

                try
                {
                    var byName = VehicleInfo.FromName(entry.name);
                    if (byName != null)
                        return byName;
                }
                catch (Exception ex)
                {
                    Plugin.logger.LogInfo(
                        $"[ArcadeContentResolve] FromName '{entry.name}': {ex.Message}");
                }
            }

            if (!string.IsNullOrEmpty(entry.name) || entry.prefab != null)
            {
                Plugin.logger.LogInfo(
                    $"[ArcadeContentResolve] vehicle '{entry.name}' using SaveData instance (no live catalog match)");
                return entry;
            }

            return null;
        }

        static VehicleInfo FindInTeamVehicles(VehicleInfo entry)
        {
            GameInfoContainer gic = null;
            try { gic = WCampaign.GetUserGameInfo(); }
            catch { return null; }
            if (gic?.team == null)
                return null;

            foreach (var info in gic.team)
            {
                if (info == null)
                    continue;

                IEnumerable<VehicleInfo> all;
                try { all = info.AllVehicles(); }
                catch { continue; }
                if (all == null)
                    continue;

                foreach (var v in all)
                {
                    if (v == null)
                        continue;
                    if (ReferenceEquals(v, entry))
                        return v;
                    if (VehicleNamesMatch(v, entry))
                        return v;
                    if (entry.prefab != null && v.prefab != null && ReferenceEquals(v.prefab, entry.prefab))
                        return v;
                }
            }

            return null;
        }

        public static WeaponManager.WeaponEntry[] ResolveLiveWeapons(WeaponManager.WeaponEntry[] entries, out int skipped)
        {
            skipped = 0;
            if (entries == null || entries.Length == 0)
                return Array.Empty<WeaponManager.WeaponEntry>();

            var list = new List<WeaponManager.WeaponEntry>(entries.Length);
            foreach (var e in entries)
            {
                if (e == null)
                {
                    skipped++;
                    continue;
                }
                var live = ResolveLiveWeaponEntry(e);
                if (live == null)
                {
                    skipped++;
                    Plugin.logger.LogInfo($"[ArcadeContentResolve] defer weapon '{e.name}' (not in live catalog)");
                    continue;
                }
                list.Add(live);
            }
            return list.ToArray();
        }

        public static VehicleInfo[] ResolveLiveVehicles(VehicleInfo[] entries, out int skipped)
        {
            skipped = 0;
            if (entries == null || entries.Length == 0)
                return Array.Empty<VehicleInfo>();

            var list = new List<VehicleInfo>(entries.Length);
            foreach (var e in entries)
            {
                if (e == null)
                {
                    skipped++;
                    continue;
                }
                var live = ResolveLiveVehicleInfo(e);
                if (live == null)
                {
                    skipped++;
                    Plugin.logger.LogInfo($"[ArcadeContentResolve] defer vehicle '{e.name}' (not in live catalog)");
                    continue;
                }
                list.Add(live);
            }
            return list.ToArray();
        }

        /// <summary>
        /// Drop vehicles that would NRE official SetupShop spawn lookups
        /// </summary>
        public static VehicleInfo[] FilterSpawnableVehicles(VehicleInfo[] entries, out int dropped)
        {
            dropped = 0;
            if (entries == null || entries.Length == 0)
                return Array.Empty<VehicleInfo>();

            TeamInfo teamInfo = null;
            try
            {
                var gic = WCampaign.GetUserGameInfo();
                if (gic?.team != null && gic.team.Length > 0)
                    teamInfo = gic.team[0];
            }
            catch { /* ignore */ }

            if (teamInfo == null)
                return entries;

            var list = new List<VehicleInfo>(entries.Length);
            foreach (var v in entries)
            {
                if (v == null)
                {
                    dropped++;
                    continue;
                }
                if (!HasVehicleSpawnTier(teamInfo, v))
                {
                    dropped++;
                    Plugin.logger.LogInfo(
                        $"[ArcadeContentResolve] drop unspawnable shop vehicle '{v.name}'");
                    continue;
                }
                list.Add(v);
            }
            return list.ToArray();
        }

        static bool HasVehicleSpawnTier(TeamInfo teamInfo, VehicleInfo vehicle)
        {
            try
            {
                var spawns = teamInfo.GetAvailableSpawnsForVehicle(vehicle);
                if (spawns == null)
                    return false;
                foreach (var _ in spawns)
                    return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Build a true 1-based Lua sequence table for PlayDraw / ipairs
        /// </summary>
        public static bool TryCreateLuaSequenceTable(ScriptedBehaviour sb, object[] items, out object tableArg)
        {
            tableArg = null;
            if (sb == null)
                return false;

            ScriptEngine engine;
            try { engine = EngineRef(sb); }
            catch { return false; }
            if (engine == null)
                return false;

            try
            {
                DynValue table = engine.CreateTable(Array.Empty<DynValue>());
                if (table == null || table.Type != DataType.Table)
                    return false;

                int idx = 1;
                if (items != null)
                {
                    foreach (var item in items)
                    {
                        if (item == null)
                            continue;
                        DynValue dv = engine.CreateDynValue(item);
                        if (dv == null || dv.IsNil())
                            continue;
                        table.Table.Set(idx++, dv);
                    }
                }

                tableArg = table;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeContentResolve] CreateLuaSequenceTable: {ex.Message}");
                return false;
            }
        }

        public static bool TryCreateLuaWeaponTable(
            ScriptedBehaviour sb, WeaponManager.WeaponEntry[] entries, out object tableArg)
        {
            tableArg = null;
            if (entries == null)
                entries = Array.Empty<WeaponManager.WeaponEntry>();
            var objs = new object[entries.Length];
            for (int i = 0; i < entries.Length; i++)
                objs[i] = entries[i];
            return TryCreateLuaSequenceTable(sb, objs, out tableArg);
        }

        public static bool TryCreateLuaVehicleTable(
            ScriptedBehaviour sb, VehicleInfo[] entries, out object tableArg)
        {
            tableArg = null;
            if (entries == null)
                entries = Array.Empty<VehicleInfo>();
            var objs = new object[entries.Length];
            for (int i = 0; i < entries.Length; i++)
                objs[i] = entries[i];
            return TryCreateLuaSequenceTable(sb, objs, out tableArg);
        }

        /// <summary>
        /// Normalize map paths to a scene basename for ResolveMapByName
        /// </summary>
        public static string NormalizeMapSceneName(string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName))
                return sceneName;

            string s = sceneName.Trim();
            bool looksPath = s.IndexOf('\\') >= 0 || s.IndexOf('/') >= 0
                || s.EndsWith(".rfld", StringComparison.OrdinalIgnoreCase)
                || (s.Length >= 2 && s[1] == ':');
            if (!looksPath)
                return s;

            try
            {
                string file = System.IO.Path.GetFileName(s);
                if (string.IsNullOrEmpty(file))
                    file = s;
                string noExt = System.IO.Path.GetFileNameWithoutExtension(file);
                return string.IsNullOrEmpty(noExt) ? file : noExt;
            }
            catch
            {
                return s;
            }
        }

        static bool WeaponNamesMatch(WeaponManager.WeaponEntry a, WeaponManager.WeaponEntry b)
        {
            if (a.nameHash != 0 && b.nameHash != 0 && a.nameHash == b.nameHash)
                return true;
            if (string.IsNullOrEmpty(a.name) || string.IsNullOrEmpty(b.name))
                return false;
            return string.Equals(a.name, b.name, StringComparison.Ordinal);
        }

        static bool VehicleNamesMatch(VehicleInfo a, VehicleInfo b)
        {
            if (string.IsNullOrEmpty(a.name) || string.IsNullOrEmpty(b.name))
                return false;
            return string.Equals(a.name, b.name, StringComparison.OrdinalIgnoreCase);
        }
    }
}

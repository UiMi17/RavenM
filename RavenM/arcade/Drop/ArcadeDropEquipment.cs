using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using Lua;
using MoonSharp.Interpreter;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;
using UnityEngine.Video;

namespace RavenM.Arcade
{
    /// <summary>
    /// Host-auth equipment SpawnCards / PlayDraw
    /// </summary>
    public static class ArcadeDropEquipment
    {
        /// <summary>
        /// Run host-auth SpawnCards via PlayDraw from UnsavedWeapons
        /// </summary>
        public static void RunHostAuthSpawnCards(ScriptedBehaviour equipmentCategory)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            if (ArcadeDropRuntime.spawnCardsInFlight)
            {
                Plugin.logger.LogInfo(
                    "[ArcadeDropSync] SpawnCards redirect skipped — already drawing");
                return;
            }
            if (Time.unscaledTime - ArcadeDropRuntime.lastPlayDrawAt < 3f && !string.IsNullOrEmpty(ArcadeDropRuntime.lastPlayFingerprint))
            {
                Plugin.logger.LogInfo(
                    "[ArcadeDropSync] SpawnCards redirect skipped — PlayDraw within 3s");
                return;
            }

            SaveData save = null;
            try
            {
                if (CampaignState.HasActiveCampaign())
                    save = CampaignState.GetSaveData();
            }
            catch { /* ignore */ }

            var eq = equipmentCategory;
            if (eq == null || !ArcadeLuaFind.SafeHasMethod(eq, "SetAvailableEquipment"))
            {
                eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                    ?? ArcadeLuaFind.FindWithMethod("SpawnCards")
                    ?? ArcadeLuaFind.FindWithMethod("SetAvailableEquipment");
            }

            ArcadeDropRuntime.spawnCardsInFlight = true;
            bool prev = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                if (eq != null)
                {
                    ArcadeLuaFind.ActivateHierarchy(eq.gameObject);
                    if (ArcadeLuaFind.SafeHasMethod(eq, "SetAvailableEquipment"))
                    {
                        try { eq.Call("SetAvailableEquipment", Array.Empty<object>()); }
                        catch (Exception ex)
                        {
                            Plugin.logger.LogWarning(
                                $"[ArcadeDropSync] SetAvailableEquipment: {ex.Message}");
                        }
                    }
                }

                ArcadeDropTargets.EnsureDropTargetsActive();

                TryPlayHostDraw(save, force: true, fromSpawnCards: true);
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prev;
                ArcadeDropRuntime.spawnCardsInFlight = false;
            }
        }

        public static void TryPlayHostDraw(SaveData save)
        {
            TryPlayHostDraw(save, force: false, fromSpawnCards: false);
        }

        public static void TryPlayHostDraw(SaveData save, bool force, bool fromSpawnCards)
        {
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;
            if (!ArcadeSession.IsNonHostClient())
                return;

            WeaponManager.WeaponEntry[] unsaved = null;
            try
            {
                if (save != null)
                    unsaved = save.GetWeaponEntryArray(ArcadeDropRuntime.UnsavedWeaponsKey);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] read UnsavedWeapons: {ex.Message}");
            }

            if (unsaved != null && unsaved.Length > 0)
                ArcadeDropRuntime.pendingUnsaved = unsaved;
            else if (ArcadeDropRuntime.pendingUnsaved != null && ArcadeDropRuntime.pendingUnsaved.Length > 0)
                unsaved = ArcadeDropRuntime.pendingUnsaved;
            else
                return;

            unsaved = ArcadeContentResolve.ResolveLiveWeapons(unsaved, out int skippedWeapons);
            if (skippedWeapons > 0 && (unsaved == null || unsaved.Length == 0))
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] PlayDraw deferred — weapons not in live catalog yet");
                return;
            }
            if (unsaved != null && unsaved.Length > 0)
                ArcadeDropRuntime.pendingUnsaved = unsaved;

            string fp = Fingerprint(unsaved);
            if (fp == ArcadeDropRuntime.lastPlayFingerprint && Time.unscaledTime - ArcadeDropRuntime.lastPlayDrawAt < 3f)
            {
                Plugin.logger.LogInfo(
                    "[ArcadeDropSync] PlayDraw skipped — same fingerprint within 3s");
                return;
            }
            if (!force && fp == ArcadeDropRuntime.lastPlayFingerprint)
                return;

            SplitWeaponsTools(unsaved, out var weapons, out var tools);
            if (weapons.Length == 0 && tools.Length == 0)
                return;

            ArcadeDropTargets.EnsureDropTargetsActive();

            var sequence = ArcadeLuaFind.FindByBehaviour("UnlockCardSequence")
                ?? ArcadeLuaFind.FindWithMethod("PlayDraw");

            if (sequence == null)
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] UnlockCardSequence not ready yet");
                return;
            }

            if (!ArcadeLuaFind.SafeHasMethod(sequence, "PlayDraw"))
            {
                Plugin.logger.LogWarning(
                    $"[ArcadeDropSync] PlayDraw missing on go={sequence.gameObject.name} name={ArcadeLuaFind.BehaviourNameOf(sequence)}");
                return;
            }

            bool prevRebuild = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                ArcadeLuaFind.ActivateHierarchy(sequence.gameObject);
                if (!sequence.gameObject.activeSelf)
                    sequence.gameObject.SetActive(true);

                if (!EnsureUnlockCardSequenceStarted(sequence))
                {
                    Plugin.logger.LogInfo("[ArcadeDropSync] UnlockCardSequence Start pending (chestRoot)");
                    return;
                }

                EnsureSequenceCamerasEnabled(sequence);

                if (!ArcadeContentResolve.TryCreateLuaWeaponTable(sequence, weapons, out object wArg)
                    || !ArcadeContentResolve.TryCreateLuaWeaponTable(sequence, tools, out object tArg))
                {
                    Plugin.logger.LogWarning("[ArcadeDropSync] PlayDraw Lua table build failed — retry");
                    return;
                }

                DynValue durationDv = sequence.Call("PlayDraw", new object[] { wArg, tArg });

                if (!HasChestRoot(sequence))
                {
                    Plugin.logger.LogWarning("[ArcadeDropSync] PlayDraw left chestRoot unset — not fingerprinting");
                    return;
                }

                float delay = 0.5f;
                if (durationDv != null && durationDv.Type == DataType.Number)
                    delay = Mathf.Max(0.1f, (float)durationDv.Number);
                ScheduleEnableButtons(delay);

                ArcadeDropRuntime.lastPlayFingerprint = fp;
                ArcadeDropRuntime.lastPlayDrawAt = Time.unscaledTime;
                ArcadeDropRuntime.pendingUnsaved = null;
                Plugin.logger.LogInfo(
                    $"[ArcadeDropSync] PlayDraw weapons={weapons.Length} tools={tools.Length} " +
                    $"delay={delay:F2} fromSpawnCards={fromSpawnCards} " +
                    $"go={sequence.gameObject.name} name={ArcadeLuaFind.BehaviourNameOf(sequence)}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] PlayDraw failed: {ex.Message}");
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prevRebuild;
            }
        }

        internal static void ScheduleEnableButtons(float delay)
        {
            try
            {
                var eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                    ?? ArcadeLuaFind.FindWithMethod("SpawnCards");
                if (eq != null && ArcadeLuaFind.SafeHasMethod(eq, "EnableButtons"))
                {
                    eq.StartCoroutine(eq.Call("EnableButtons", new object[] { delay }));
                    return;
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] EnableButtons: {ex.Message}");
            }

            try
            {
                ArcadeDropRuntime.SendGlobalSignal("show reroll");
                ArcadeDropRuntime.SendGlobalSignal("show confirm");
            }
            catch { /* best-effort */ }
        }

        internal static bool HasChestRoot(ScriptedBehaviour sequence)
        {
            DynValue chest = ArcadeLuaFind.GetSelfField(sequence, "chestRoot");
            return chest != null && chest.Type != DataType.Nil && !chest.IsNil();
        }

        internal static void EnsureSequenceCamerasEnabled(ScriptedBehaviour sequence)
        {
            if (sequence == null)
                return;
            try
            {
                foreach (var cam in sequence.GetComponentsInChildren<Camera>(true))
                {
                    if (cam == null || ArcadeLobbyPhaseApply.IsUnderLootboxCinematic(cam.transform))
                        continue;
                    cam.enabled = true;
                }

                var camGo = ArcadeLuaFind.ResolveNamedTarget(sequence, "Camera")
                    ?? ArcadeLuaFind.ResolveNamedTarget(sequence, "CameraObj");
                if (camGo != null && !ArcadeLobbyPhaseApply.IsUnderLootboxCinematic(camGo.transform))
                {
                    ArcadeLobbyPhaseApply.ActivateHierarchyExceptLootboxRoots(camGo);
                    foreach (var cam in camGo.GetComponentsInChildren<Camera>(true))
                    {
                        if (cam != null && !ArcadeLobbyPhaseApply.IsUnderLootboxCinematic(cam.transform))
                            cam.enabled = true;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] sequence camera: {ex.Message}");
            }
        }

        internal static bool EnsureUnlockCardSequenceStarted(ScriptedBehaviour sequence)
        {
            if (HasChestRoot(sequence))
                return true;

            if (!ArcadeLuaFind.SafeHasMethod(sequence, "Start"))
                return false;

            bool prev = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                try
                {
                    var lobby = ArcadeLuaFind.FindByBehaviour("ArcadeLobby")
                        ?? ArcadeLuaFind.FindWithMethod("SetAvailableEquipment");
                    if (lobby != null && ArcadeLuaFind.SafeHasMethod(lobby, "SetAvailableEquipment"))
                        lobby.Call("SetAvailableEquipment", Array.Empty<object>());
                }
                catch { /* best-effort */ }

                sequence.Call("Start", Array.Empty<object>());
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] UnlockCardSequence Start: {ex.Message}");
                return false;
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prev;
            }

            return HasChestRoot(sequence);
        }

        static object ToLuaArrayArg(ScriptedBehaviour sb, WeaponManager.WeaponEntry[] entries)
        {
            if (ArcadeContentResolve.TryCreateLuaWeaponTable(sb, entries, out object table))
                return table;
            Plugin.logger.LogWarning("[ArcadeDropSync] ToLuaArrayArg failed — empty table");
            if (ArcadeContentResolve.TryCreateLuaWeaponTable(sb, Array.Empty<WeaponManager.WeaponEntry>(), out object empty))
                return empty;
            return Array.Empty<WeaponManager.WeaponEntry>();
        }

        internal static void SplitWeaponsTools(
            WeaponManager.WeaponEntry[] unsaved,
            out WeaponManager.WeaponEntry[] weapons,
            out WeaponManager.WeaponEntry[] tools)
        {
            var w = new List<WeaponManager.WeaponEntry>();
            var t = new List<WeaponManager.WeaponEntry>();
            foreach (var e in unsaved)
            {
                if (e == null)
                    continue;
                if (IsToolSlot(e.slot))
                    t.Add(e);
                else
                    w.Add(e);
            }
            weapons = w.ToArray();
            tools = t.ToArray();
        }

        internal static bool IsToolSlot(WeaponManager.WeaponSlot slot)
        {
            return slot == WeaponManager.WeaponSlot.Gear
                || slot == WeaponManager.WeaponSlot.LargeGear;
        }

        internal static string Fingerprint(WeaponManager.WeaponEntry[] entries)
        {
            var sb = new StringBuilder(entries.Length * 16);
            foreach (var e in entries)
            {
                if (e == null)
                    continue;
                sb.Append(e.name ?? "");
                sb.Append('|');
            }
            return sb.ToString();
        }
    }
}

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
    /// Host UnlockedVehicles reveal on guests
    /// </summary>
    public static class ArcadeDropVehicle
    {
        public static void TryApplyVehicleUnlock(SaveData save)
        {
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;
            if (!ArcadeSession.IsNonHostClient())
                return;
            if (save == null)
                return;

            bool metaVehiclePhase = ArcadeSession.LastLobbyUiPhase == ArcadeSession.LobbyPhaseVehicle
                || ArcadeSession.LastAppliedLobbyUiPhase == ArcadeSession.LobbyPhaseVehicle;
            bool shellActive = IsVehicleDropShellActive();

            VehicleInfo[] unlocked = null;
            try
            {
                unlocked = save.GetVehicleInfoArray(ArcadeDropRuntime.UnlockedVehiclesKey);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] read UnlockedVehicles: {ex.Message}");
                return;
            }

            if (unlocked == null || unlocked.Length == 0)
                return;

            if (!shellActive && !metaVehiclePhase)
            {
                if (ArcadeDropRuntime.preShellUnlockedCount < 0)
                    ArcadeDropRuntime.preShellUnlockedCount = unlocked.Length;
                return;
            }

            VehicleInfo vehicle = unlocked[unlocked.Length - 1];
            vehicle = ArcadeContentResolve.ResolveLiveVehicleInfo(vehicle);
            if (vehicle == null)
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] vehicle reveal deferred — not in live catalog");
                return;
            }

            int gold = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.CurrentGoldKey, -1);
            string fp = VehicleFingerprint(unlocked);
            if (fp == ArcadeDropRuntime.lastVehicleFingerprint)
                return;

            if (!ArcadeDropRuntime.vehicleBaselineArmed)
            {
                int baseline = ArcadeDropRuntime.preShellUnlockedCount >= 0 ? ArcadeDropRuntime.preShellUnlockedCount : unlocked.Length;
                ArcadeDropRuntime.vehicleBaselineArmed = true;
                if (unlocked.Length <= baseline)
                {
                    ArcadeDropRuntime.lastVehicleFingerprint = fp;
                    ArcadeDropRuntime.lastVehicleGold = gold;
                    ArcadeDropRuntime.preShellUnlockedCount = unlocked.Length;
                    Plugin.logger.LogInfo(
                        $"[ArcadeDropSync] vehicle baseline armed count={unlocked.Length} last={vehicle.name}");
                    return;
                }

                Plugin.logger.LogInfo(
                    $"[ArcadeDropSync] vehicle unlock arrived before shell baseline={baseline} now={unlocked.Length}");
            }

            bool bonusGold = ArcadeDropRuntime.lastVehicleGold != int.MinValue
                && gold >= 0
                && ArcadeDropRuntime.lastVehicleGold >= 0
                && gold == ArcadeDropRuntime.lastVehicleGold + ArcadeDropRuntime.BonusGoldAmount;

            if (!PlayVehicleReveal(vehicle, bonusGold))
                return;

            ArcadeDropRuntime.lastVehicleFingerprint = fp;
            ArcadeDropRuntime.lastVehicleGold = gold;
            ArcadeDropRuntime.preShellUnlockedCount = unlocked.Length;
        }

        /// <summary>
        /// Play the post-pick vehicle reveal without local SelectPlate
        /// </summary>
        internal static bool PlayVehicleReveal(VehicleInfo vehicleInfo, bool bonusGold)
        {
            EnsureVehicleShellActive();

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("PrintPlateText")
                ?? ArcadeLuaFind.FindWithMethod("MoveAlongPath");
            var category = ArcadeLuaFind.FindByBehaviour("VehicleCategory")
                ?? ArcadeLuaFind.FindWithMethod("SpawnVehicle");

            if (carousel == null || category == null)
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] vehicle reveal shell not ready");
                return false;
            }

            if (!ArcadeLuaFind.SafeHasMethod(category, "SpawnVehicle"))
            {
                Plugin.logger.LogWarning("[ArcadeDropSync] SpawnVehicle missing");
                return false;
            }

            bool prevRebuild = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                ArcadeLuaFind.ActivateHierarchy(carousel.gameObject);
                ArcadeLuaFind.ActivateHierarchy(category.gameObject);

                ArcadeDropCarousel.EnsureCarouselTransforms(carousel);
                var vehicleTransformGo = ArcadeLuaFind.ResolveNamedTarget(carousel, "VehicleTransform");
                var unlockedContainer = ArcadeLuaFind.ResolveNamedTarget(carousel, "UnlockedVehicleContainer");
                Transform vehicleParent = null;
                if (vehicleTransformGo != null)
                    vehicleParent = vehicleTransformGo.transform;
                else if (ArcadeDropCarousel.TryGetUnityTransform(ArcadeLuaFind.GetSelfField(carousel, "vehicleTransform"), out Transform selfVt))
                    vehicleParent = selfVt;

                if (vehicleParent == null)
                {
                    Plugin.logger.LogWarning("[ArcadeDropSync] vehicleTransform missing — cannot spawn visibly");
                    return false;
                }

                if (ArcadeDropRuntime.HostDrivenBrake)
                {
                    ArcadeLuaFind.SetSelfBool(carousel, "hasSelection", true);
                    ArcadeLuaFind.SetSelfBool(carousel, "allowApplyBrakes", false);
                    ArcadeLuaFind.SetSelfBool(carousel, "applyBrakes", false);
                    ArcadeLuaFind.SetSelfNumber(carousel, "turnSpeed", 0);
                }
                else
                {
                    ArcadeDropCarousel.StopCarouselMotor(carousel);
                }

                ArcadeDropCarousel.TryEnsureSelectedPlate(carousel);
                ArcadeDropCarousel.ReparentSelectedPlateToCarousel(carousel);

                if (ArcadeLuaFind.SafeHasMethod(carousel, "DoMove"))
                {
                    try
                    {
                        DynValue hp = ArcadeLuaFind.GetSelfField(carousel, "highlightPoint");
                        object highlight = hp != null && hp.Type == DataType.UserData ? hp.ToObject() : null;
                        if (highlight != null)
                            carousel.Call("DoMove", new object[] { highlight, Quaternion.identity, 0.3f });
                    }
                    catch (Exception ex)
                    {
                        Plugin.logger.LogWarning($"[ArcadeDropSync] DoMove: {ex.Message}");
                    }
                }

                ArcadeDropRuntime.SendGlobalSignal("play carousel_showPlate");

                var carouselGo = ArcadeLuaFind.ResolveNamedTarget(carousel, "Carousel");
                if (carouselGo != null)
                    carouselGo.SetActive(false);
                else if (ArcadeDropCarousel.TryGetUnityTransform(ArcadeLuaFind.GetSelfField(carousel, "carousel"), out Transform ct))
                    ct.gameObject.SetActive(false);

                if (unlockedContainer != null)
                    unlockedContainer.SetActive(true);

                DestroyVehicleImposter(ArcadeDropRuntime.lastVehicleImposter);
                ArcadeDropRuntime.lastVehicleImposter = null;
                ArcadeDropCarousel.DestroyLuaSpawnedVehicle(carousel);

                string plateName = FormatVehicleName(vehicleInfo.name ?? "");
                if (ArcadeLuaFind.SafeHasMethod(carousel, "PrintPlateText") && !string.IsNullOrEmpty(plateName))
                {
                    try
                    {
                        carousel.Call("PrintPlateText", new object[] { plateName });
                    }
                    catch (Exception ex)
                    {
                        Plugin.logger.LogWarning($"[ArcadeDropSync] PrintPlateText: {ex.Message}");
                    }
                }

                ArcadeDropRuntime.SendGlobalSignal("play carousel_pressedPlate");

                int childBefore = vehicleParent.childCount;
                object spawned = null;
                try
                {
                    DynValue result = category.Call("SpawnVehicle", new object[] { vehicleInfo, vehicleParent });
                    if (result != null)
                    {
                        if (result.Type == DataType.UserData && result.UserData != null)
                            spawned = result.UserData.Object;
                        else
                        {
                            try { spawned = result.ToObject(); }
                            catch { /* ignore */ }
                        }
                        Plugin.logger.LogInfo(
                            $"[ArcadeDropSync] SpawnVehicle result type={result.Type} " +
                            $"obj={(spawned != null ? spawned.GetType().Name : "null")}");
                    }
                }
                catch (Exception ex)
                {
                    Plugin.logger.LogWarning($"[ArcadeDropSync] SpawnVehicle: {ex.Message}");
                    return false;
                }

                if (spawned is GameObject go)
                    ArcadeDropRuntime.lastVehicleImposter = go;
                else if (spawned is Component c)
                    ArcadeDropRuntime.lastVehicleImposter = c.gameObject;

                if (ArcadeDropRuntime.lastVehicleImposter == null && vehicleParent.childCount > childBefore)
                {
                    ArcadeDropRuntime.lastVehicleImposter = vehicleParent.GetChild(vehicleParent.childCount - 1).gameObject;
                    Plugin.logger.LogInfo(
                        $"[ArcadeDropSync] SpawnVehicle adopted child={ArcadeDropRuntime.lastVehicleImposter.name}");
                }

                bool spawnedOk = ArcadeDropRuntime.lastVehicleImposter != null;
                if (spawnedOk)
                {
                    var engine = ArcadeDropRuntime.EngineRef(carousel);
                    if (engine != null)
                        ArcadeLuaFind.SetSelfField(carousel, "spawnedVehicle", engine.CreateDynValue(ArcadeDropRuntime.lastVehicleImposter));
                }

                bool canAnimatePlate = ArcadeDropCarousel.TryGetSelectedPlateTransform(carousel, out _);
                bool canSpinVehicle = vehicleParent != null;

                if (canAnimatePlate && ArcadeLuaFind.SafeHasMethod(carousel, "MoveAlongPath"))
                {
                    try { carousel.Call("MoveAlongPath", Array.Empty<object>()); }
                    catch (Exception ex) { Plugin.logger.LogWarning($"[ArcadeDropSync] MoveAlongPath: {ex.Message}"); }
                }
                else
                {
                    ArcadeLuaFind.SetSelfBool(carousel, "moveAlongPath", false);
                }

                if (canSpinVehicle && ArcadeLuaFind.SafeHasMethod(carousel, "RotateVehicle"))
                {
                    try { carousel.Call("RotateVehicle", Array.Empty<object>()); }
                    catch (Exception ex) { Plugin.logger.LogWarning($"[ArcadeDropSync] RotateVehicle: {ex.Message}"); }
                }
                else
                {
                    ArcadeLuaFind.SetSelfBool(carousel, "spinVehicle", false);
                }

                ArcadeDropRuntime.SendGlobalSignal("play carousel_vehicleTurn");

                if (bonusGold && ArcadeLuaFind.SafeHasMethod(carousel, "ShowBonusGold"))
                {
                    try { carousel.Call("ShowBonusGold", Array.Empty<object>()); }
                    catch (Exception ex) { Plugin.logger.LogWarning($"[ArcadeDropSync] ShowBonusGold: {ex.Message}"); }
                }
                else if (bonusGold)
                {
                    ArcadeDropRuntime.SendGlobalSignal("play bonus_gold");
                }

                ArcadeDropRuntime.SendGlobalSignal("show confirm");
                ArcadeDropRuntime.SendGlobalSignal("show reroll");

                ArcadeDropRuntime.HostDrivenBrake = false;
                Plugin.logger.LogInfo(
                    $"[ArcadeDropSync] vehicle reveal name={vehicleInfo.name} bonus={bonusGold} " +
                    $"spawned={spawnedOk} parent={vehicleParent.name} go={carousel.gameObject.name}");
                return spawnedOk;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] vehicle reveal failed: {ex.Message}");
                return false;
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prevRebuild;
            }
        }

        internal static void EnsureVehicleShellActive()
        {
            var mgr = ArcadeLuaFind.FindGoByNameOrAlias("VehicleManager", "Vehicle Category Manager");
            if (mgr != null)
                ArcadeLuaFind.ActivateHierarchy(mgr);

            var category = ArcadeLuaFind.FindByBehaviour("VehicleCategory")
                ?? ArcadeLuaFind.FindWithMethod("SpawnVehicle");
            if (category != null)
                ArcadeLuaFind.ActivateHierarchy(category.gameObject);

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("PrintPlateText");
            if (carousel != null)
                ArcadeLuaFind.ActivateHierarchy(carousel.gameObject);
        }

        internal static bool IsVehicleDropShellActive()
        {
            try
            {
                var mgr = ArcadeLuaFind.FindGoByNameOrAlias("VehicleManager");
                if (mgr != null && mgr.activeInHierarchy)
                    return true;
            }
            catch { /* ignore */ }

            var carousel = ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel")
                ?? ArcadeLuaFind.FindWithMethod("PrintPlateText")
                ?? ArcadeLuaFind.FindWithMethod("MoveAlongPath");
            try
            {
                return carousel != null && carousel.gameObject != null && carousel.gameObject.activeInHierarchy;
            }
            catch
            {
                return false;
            }
        }

        internal static void DestroyVehicleImposter(GameObject go)
        {
            if (go == null)
                return;
            try { UnityEngine.Object.Destroy(go); }
            catch { /* ignore */ }
        }

        internal static void ClearChildren(Transform parent)
        {
            if (parent == null)
                return;
            try
            {
                for (int i = parent.childCount - 1; i >= 0; i--)
                {
                    var child = parent.GetChild(i);
                    if (child != null)
                        UnityEngine.Object.Destroy(child.gameObject);
                }
            }
            catch { /* ignore */ }
        }

        /// <summary>
        /// Format a vehicle name the way VehiclePlateCarousel prints plates
        /// </summary>
        internal static string FormatVehicleName(string originalName)
        {
            if (string.IsNullOrEmpty(originalName))
                return "";

            int n = originalName.Length;
            var nextIsWhitespace = new bool[n + 1];
            for (int i = 0; i < n - 1; i++)
                nextIsWhitespace[i] = originalName[i + 1] == ' ';
            nextIsWhitespace[n - 1] = true;
            nextIsWhitespace[0] = true;

            var result = new StringBuilder(n);
            char previous = '\0';
            for (int i = 0; i < n; i++)
            {
                char current = char.ToUpperInvariant(originalName[i]);
                if (current == 'C' && i < n - 1 && char.ToUpperInvariant(originalName[i + 1]) == 'K')
                    current = 'K';

                if (current == previous)
                    continue;

                if (current == ' ')
                {
                    result.Append('-');
                }
                else
                {
                    bool isVowel = ArcadeDropRuntime.Vowels.Contains(current);
                    if (nextIsWhitespace[i] || !isVowel)
                        result.Append(current);
                }

                previous = current;
            }

            return result.ToString();
        }

        internal static string VehicleFingerprint(VehicleInfo[] unlocked)
        {
            var sb = new StringBuilder(unlocked.Length * 16);
            foreach (var v in unlocked)
            {
                if (v == null)
                    continue;
                sb.Append(v.name ?? v.ToString());
                sb.Append('|');
            }
            return sb.ToString();
        }
    }
}

using System;
using Lua;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Category drop shell activation and equipment lootbox preview teardown
    /// </summary>
    public static class ArcadeLobbyDropShell
    {
        /// <summary>
        /// Open category drop shell; equipment wakes preview targets, other categories tear them down
        /// </summary>
        internal static void ApplyCategoryDrop(string pickTriggerName, string managerName)
        {
            ArcadeLobbyPhaseRuntime.EnsureLobbyShellReady();

            if (!ArcadeSession.IntroFullyApplied)
            {
                ArcadeLobbyIntro.SkipIntroTimelineForGuest();
                ArcadeLobbyIntro.ForceCategoryPanelVisible();
                if (ArcadeLobbyPhaseApply.IsCategoryPanelReady())
                    ArcadeSession.IntroFullyApplied = true;
            }

            ArcadeLobbyPhaseRuntime.SetShopMenuActive(false);
            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName, false);
            ArcadeLobbyPhaseRuntime.ActivateHierarchy(managerName);

            bool equipment = managerName == ArcadeLobbyPhaseRuntime.EquipmentManagerName;
            if (equipment)
                ArcadeDropSync.EnsureDropTargetsActive();
            else
                DeactivateEquipmentCinematicPreview();

            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.CategoryPanelName, false);

            var cards = ArcadeLuaFind.FindByBehaviour("UnlockCardSequence")
                ?? ArcadeLuaFind.FindWithMethod("PlayDraw");
            var eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                ?? ArcadeLuaFind.FindWithMethod("SpawnCards");
            var previewScene = eq != null
                ? ArcadeLuaFind.ResolveNamedTarget(eq, "PreviewScene")
                : null;
            var box = eq != null
                ? ArcadeLuaFind.ResolveNamedTarget(eq, "BoxDropPreview")
                : null;
            bool managerOk = ArcadeLobbyPhaseRuntime.FindGoByName(managerName) != null
                && ArcadeLobbyPhaseRuntime.IsActiveByName(managerName);

            Plugin.logger.LogInfo(
                $"[ArcadeLobbyPhase] drop shell manager={managerOk} equipment={equipment} " +
                $"preview={previewScene != null} box={box != null} " +
                $"cam={ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.PreviewCameraName) != null} " +
                $"cards={cards != null} name={(cards != null ? ArcadeLuaFind.BehaviourNameOf(cards) : "?")} " +
                $"firedPick=False guestNoPick=True pick={pickTriggerName}");
            ArcadeLobbyCameras.LogViewportState("drop-shell");
        }

        /// <summary>
        /// Hide equipment lootbox/heli preview outside the equipment drop
        /// </summary>
        internal static void DeactivateEquipmentCinematicPreview()
        {
            ArcadeLobbyCameras.ReleaseLootboxOverrideCamera();
            foreach (var name in new[]
            {
                "LootboxPreview", "LootBoxPreview", "Lootbox_DropAvatar", "BoxDropPreview",
                ArcadeLobbyPhaseRuntime.PreviewSceneName, "Blackhawk", "Lootbox_Drop"
            })
            {
                var go = ArcadeLobbyPhaseRuntime.FindGoByName(name);
                if (go != null && go.activeSelf)
                {
                    try { go.SetActive(false); }
                    catch { /* ignore */ }
                }
            }

            var eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                ?? ArcadeLuaFind.FindWithMethod("SpawnCards");
            if (eq == null)
                return;
            foreach (var target in new[] { "PreviewScene", "BoxDropPreview", "LootboxPreview" })
            {
                var go = ArcadeLuaFind.ResolveNamedTarget(eq, target);
                if (go != null && go.activeSelf)
                {
                    try { go.SetActive(false); }
                    catch { /* ignore */ }
                }
            }
        }

        internal static void EnsureLootboxChildrenActiveSelf(GameObject preview)
        {
            if (preview == null)
                return;
            foreach (var name in new[] { "Lootbox_Drop", "Lootbox drop with wires", "Blackhawk" })
            {
                foreach (var t in preview.GetComponentsInChildren<Transform>(true))
                {
                    if (t == null || t.gameObject == preview)
                        continue;
                    if (!string.Equals(t.name, name, StringComparison.OrdinalIgnoreCase))
                        continue;
                    try
                    {
                        if (!t.gameObject.activeSelf)
                            t.gameObject.SetActive(true);
                    }
                    catch { /* ignore */ }
                }
            }
        }

        /// <summary>Resolve LootboxPreview for the PreviewScene script target</summary>
        internal static GameObject ResolveLootboxPreview()
        {
            var go = ArcadeLobbyPhaseRuntime.FindGoByName("LootboxPreview") ?? ArcadeLobbyPhaseRuntime.FindGoByName("LootBoxPreview");
            if (go != null)
                return go;

            var eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                ?? ArcadeLuaFind.FindWithMethod("SpawnCards");
            if (eq != null)
            {
                go = ArcadeLuaFind.ResolveNamedTarget(eq, "PreviewScene")
                    ?? ArcadeLuaFind.ResolveNamedTarget(eq, "LootboxPreview");
                if (go != null)
                    return go;
            }
            return null;
        }

        /// <summary>
        /// Enable PreviewCamera for non-equipment drops only
        /// </summary>
        public static void EnsureDropPreviewVisible()
        {
            if (ArcadeSession.LastLobbyUiPhase == ArcadeSession.LobbyPhaseEquipment
                || ArcadeSession.LastAppliedLobbyUiPhase == ArcadeSession.LobbyPhaseEquipment)
                return;
            ActivatePreviewCamera();
        }

        /// <summary>
        /// Ensure lootbox children are active once the host has enabled LootboxPreview
        /// </summary>
        public static void EnsureDropCinematicActive()
        {
            var preview = ResolveLootboxPreview();
            if (preview != null && preview.activeInHierarchy)
                EnsureLootboxChildrenActiveSelf(preview);
        }

        internal static bool IsLootboxCinematicRootName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            return string.Equals(name, "LootboxPreview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "LootBoxPreview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Lootbox_DropAvatar", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "BoxDropPreview", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ArcadeLobbyPhaseRuntime.PreviewSceneName, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Activate ancestors without enabling LootboxPreview / BoxDropPreview roots
        /// </summary>
        public static void ActivateHierarchyExceptLootboxRoots(GameObject go)
        {
            if (go == null)
                return;
            try
            {
                var chain = new System.Collections.Generic.List<Transform>();
                for (var t = go.transform; t != null; t = t.parent)
                    chain.Add(t);
                for (int i = chain.Count - 1; i >= 0; i--)
                {
                    var t = chain[i];
                    if (t == null)
                        continue;
                    if (IsLootboxCinematicRootName(t.name))
                        continue;
                    if (!t.gameObject.activeSelf)
                        t.gameObject.SetActive(true);
                }
            }
            catch { /* ignore */ }
        }

        /// <summary>True if transform is under LootboxPreview / BoxDropPreview / etc</summary>
        public static bool IsUnderLootboxCinematic(Transform t)
            => IsUnderLootboxCinematicRoot(t);

        internal static void ActivatePreviewCamera()
        {
            var go = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.PreviewCameraName);
            if (go == null)
            {
                var eq = ArcadeLuaFind.FindByBehaviour("EquipmentCategory")
                    ?? ArcadeLuaFind.FindWithMethod("SpawnCards");
                if (eq != null)
                    go = ArcadeLuaFind.ResolveNamedTarget(eq, "PreviewCamera")
                        ?? ArcadeLuaFind.ResolveNamedTarget(eq, "Camera");
            }

            AutoOverridePlayerCamera auto = null;
            if (go != null)
            {
                ActivateHierarchyExceptLootboxRoots(go);
                auto = go.GetComponent<AutoOverridePlayerCamera>()
                    ?? go.GetComponentInChildren<AutoOverridePlayerCamera>(true);
            }
            if (auto == null)
            {
                try
                {
                    foreach (var a in Resources.FindObjectsOfTypeAll<AutoOverridePlayerCamera>())
                    {
                        if (a == null || a.gameObject == null || !a.gameObject.scene.IsValid())
                            continue;
                        string path = a.gameObject.name ?? "";
                        if (path.IndexOf("Preview", StringComparison.OrdinalIgnoreCase) >= 0
                            || (go != null && a.transform.IsChildOf(go.transform)))
                        {
                            auto = a;
                            break;
                        }
                    }
                }
                catch { /* ignore */ }
            }

            if (auto != null
                && !IsLootboxCinematicRootName(auto.gameObject.name)
                && !IsUnderLootboxCinematicRoot(auto.transform))
            {
                ActivateHierarchyExceptLootboxRoots(auto.gameObject);
                if (auto.gameObject.activeSelf)
                    auto.gameObject.SetActive(false);
                auto.gameObject.SetActive(true);
            }

            int enabled = 0;
            if (go != null)
            {
                foreach (var cam in go.GetComponentsInChildren<Camera>(true))
                {
                    if (cam == null)
                        continue;
                    cam.enabled = true;
                    enabled++;
                }
            }

            bool previewDrawing = go != null && go.activeInHierarchy && enabled > 0;

            Plugin.logger.LogInfo(
                $"[ArcadeLobbyPhase] previewCams={enabled} previewGo={go != null} auto={auto != null} " +
                $"previewDrawing={previewDrawing} lootboxActive={(ResolveLootboxPreview() is GameObject lb && lb.activeInHierarchy)}");
        }

        internal static bool IsUnderLootboxCinematicRoot(Transform t)
        {
            while (t != null)
            {
                if (IsLootboxCinematicRootName(t.name))
                    return true;
                t = t.parent;
            }
            return false;
        }

        /// <summary>
        /// Detect the active drop phase from category managers (not PreviewCamera alone)
        /// </summary>
        internal static byte DetectActiveDropPhase()
        {
            if (ArcadeLobbyPhaseApply.IsCategoryPanelReady())
                return 255;
            if (ArcadeLobbyPhaseRuntime.IsActiveByName(ArcadeLobbyPhaseRuntime.EquipmentManagerName))
                return ArcadeSession.LobbyPhaseEquipment;
            if (ArcadeLobbyPhaseRuntime.IsActiveByName(ArcadeLobbyPhaseRuntime.VehicleManagerName))
                return ArcadeSession.LobbyPhaseVehicle;
            if (ArcadeLobbyPhaseRuntime.IsActiveByName(ArcadeLobbyPhaseRuntime.ReinforcementManagerName))
                return ArcadeSession.LobbyPhaseReinforcements;
            return 255;
        }

        internal static bool IsDropShellReady(string managerName)
        {
            if (!ArcadeLobbyPhaseRuntime.IsActiveByName(managerName))
                return false;

            if (managerName == ArcadeLobbyPhaseRuntime.VehicleManagerName)
            {
                return ArcadeLuaFind.FindByBehaviour("VehicleCategory") != null
                    || ArcadeLuaFind.FindWithMethod("SpawnVehicle") != null
                    || ArcadeLuaFind.FindByBehaviour("VehiclePlateCarousel") != null;
            }

            if (managerName == ArcadeLobbyPhaseRuntime.ReinforcementManagerName)
            {
                return ArcadeLuaFind.FindByBehaviour("ReinforcementsCategory") != null
                    || ArcadeLuaFind.FindWithMethod("Randomize") != null
                    || ArcadeLuaFind.FindWithMethod("SetIndicatorMod") != null;
            }

            if (ArcadeLuaFind.FindByBehaviour("UnlockCardSequence") == null
                && ArcadeLuaFind.FindWithMethod("PlayDraw") == null)
                return false;
            return ResolveLootboxPreview() != null;
        }

        /// <summary>
        /// Viewport diagnostics and optional FPS camera bind during equipment drop
        /// </summary>
        public static void TickPendingHeliDrop()
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.LastLobbyUiPhase != ArcadeSession.LobbyPhaseEquipment)
            {
                ArcadeLobbyPhaseRuntime.nextViewportLogAt = -1f;
                return;
            }

            if (ArcadeLobbyPhaseRuntime.nextViewportLogAt < 0f)
                ArcadeLobbyPhaseRuntime.nextViewportLogAt = Time.unscaledTime + 2f;
            if (Time.unscaledTime >= ArcadeLobbyPhaseRuntime.nextViewportLogAt)
            {
                ArcadeLobbyCameras.LogViewportState("tick");
                ArcadeLobbyPhaseRuntime.nextViewportLogAt = Time.unscaledTime + 2f;
            }

            var preview = ResolveLootboxPreview();
            if (preview != null && preview.activeInHierarchy && !ArcadeLobbyPhaseRuntime.cameraOverrideActive)
                ArcadeLobbyCameras.BindLootboxDropCamera(preview);
        }

        internal static bool IsDropStageActive()
        {
            return DetectActiveDropPhase() != 255;
        }
    }
}

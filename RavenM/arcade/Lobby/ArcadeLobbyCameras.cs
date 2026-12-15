using System;
using Lua;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Lobby drop camera bind, baseline mute, and viewport diagnostics
    /// </summary>
    public static class ArcadeLobbyCameras
    {
        /// <summary>Log which cameras are drawing</summary>
        public static void LogViewportState(string tag)
        {
            try
            {
                var preview = ArcadeLobbyDropShell.ResolveLootboxPreview();
                var clear = ArcadeLobbyPhaseRuntime.FindGoByName("ClearCamera");
                var main = ArcadeLobbyPhaseRuntime.FindGoByName("Main Camera") ?? ArcadeLobbyPhaseRuntime.FindGoByName("MainCamera");
                var dropCam = preview != null ? FindLootboxDropCamera(preview) : null;
                var previewCamGo = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.PreviewCameraName);
                var fps = ResolveFpsController();

                string CamInfo(Camera c)
                {
                    if (c == null) return "null";
                    return $"on={c.enabled} active={c.gameObject.activeInHierarchy} depth={c.depth}";
                }

                Plugin.logger.LogInfo(
                    $"[ArcadeLobbyPhase][viewport:{tag}] " +
                    $"phase={ArcadeSession.LastLobbyUiPhase} " +
                    $"lootboxActive={(preview != null && preview.activeInHierarchy)} " +
                    $"lootboxSelf={(preview != null && preview.activeSelf)} " +
                    $"dropCam={CamInfo(dropCam)} " +
                    $"previewCam={CamInfo(previewCamGo != null ? previewCamGo.GetComponent<Camera>() : null)} " +
                    $"clear={CamInfo(clear != null ? clear.GetComponentInChildren<Camera>(true) : null)} " +
                    $"mainEnabled={(main != null && main.GetComponentInChildren<Camera>(true) is Camera mc && mc.enabled)} " +
                    $"fps={(fps != null)} mutedBaseline={ArcadeLobbyPhaseRuntime.lobbyBaselineCamerasMuted} " +
                    $"camOverride={ArcadeLobbyPhaseRuntime.cameraOverrideActive} " +
                    $"allowCascade={ArcadeSession.AllowTriggerCascade} guestNoPick=True");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeLobbyPhase][viewport:{tag}] {ex.Message}");
            }
        }

        /// <summary>
        /// Official cinematic cam: Lootbox_Drop/Camera (not PreviewCamera — that is hangar depth~57)
        /// </summary>
        internal static Camera FindLootboxDropCamera(GameObject preview)
        {
            if (preview == null)
                return null;
            foreach (var t in preview.GetComponentsInChildren<Transform>(true))
            {
                if (t == null)
                    continue;
                if (!string.Equals(t.name, "Camera", StringComparison.OrdinalIgnoreCase))
                    continue;
                bool underDrop = false;
                var p = t;
                while (p != null)
                {
                    if (string.Equals(p.name, "Lootbox_Drop", StringComparison.OrdinalIgnoreCase))
                    {
                        underDrop = true;
                        break;
                    }
                    if (p.gameObject == preview)
                        break;
                    p = p.parent;
                }
                if (!underDrop)
                    continue;
                var cam = t.GetComponent<Camera>();
                if (cam != null)
                    return cam;
            }
            return null;
        }

        internal static FpsActorController ResolveFpsController()
        {
            try
            {
                if (LocalPlayer.controller != null)
                    return LocalPlayer.controller;
            }
            catch { /* ignore */ }
            try
            {
                if (FpsActorController.instance != null)
                    return FpsActorController.instance;
            }
            catch { /* ignore */ }
            try
            {
                foreach (var fps in Resources.FindObjectsOfTypeAll<FpsActorController>())
                {
                    if (fps == null || fps.gameObject == null)
                        continue;
                    try
                    {
                        if (!fps.gameObject.scene.IsValid())
                            continue;
                    }
                    catch { continue; }
                    return fps;
                }
            }
            catch { /* ignore */ }
            return null;
        }

        internal static string GetTransformPath(Transform t)
        {
            if (t == null)
                return "";
            var parts = new System.Collections.Generic.List<string>();
            while (t != null)
            {
                parts.Add(t.name);
                t = t.parent;
            }
            parts.Reverse();
            return string.Join("/", parts);
        }

        /// <summary>
        /// Bind Lootbox_Drop/Camera via SetOverrideCamera when an FPS controller exists
        /// </summary>
        public static bool BindLootboxDropCamera(GameObject lootboxPreview = null)
        {
            try
            {
                var preview = lootboxPreview ?? ArcadeLobbyDropShell.ResolveLootboxPreview();
                if (preview == null || !preview.activeInHierarchy)
                    return false;

                Camera dropCam = FindLootboxDropCamera(preview);
                FpsActorController fps = ResolveFpsController();
                if (fps == null || dropCam == null)
                    return false;

                if (!dropCam.gameObject.activeSelf)
                    dropCam.gameObject.SetActive(true);
                dropCam.enabled = true;
                fps.SetOverrideCamera(dropCam, CameraRenderOptions.DefaultThirdPerson);
                MuteLobbyBaselineCamerasAfterFpsOverride(dropCam);
                ArcadeLobbyPhaseRuntime.cameraOverrideActive = true;
                Plugin.logger.LogInfo(
                    $"[ArcadeLobbyPhase] SetOverrideCamera → {GetTransformPath(dropCam.transform)}");
                return true;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeLobbyPhase] BindLootboxDropCamera: {ex.Message}");
                return false;
            }
        }

        /// <summary>Alias for BindLootboxDropCamera</summary>
        public static bool EnsureEquipmentCinematicView(GameObject lootboxPreview = null)
            => BindLootboxDropCamera(lootboxPreview);

        internal static void EnsureClearCameraEnabled()
        {
            var clear = ArcadeLobbyPhaseRuntime.FindGoByName("ClearCamera");
            if (clear == null)
                return;
            try
            {
                if (!clear.activeSelf)
                    clear.SetActive(true);
                foreach (var c in clear.GetComponentsInChildren<Camera>(true))
                {
                    if (c != null)
                        c.enabled = true;
                }
            }
            catch { /* ignore */ }
        }

        /// <summary>Only after successful SetOverrideCamera — safe to mute ClearCamera</summary>
        internal static void MuteLobbyBaselineCamerasAfterFpsOverride(Camera keep)
        {
            foreach (var name in new[] { "ClearCamera", "ShopPreview", "GaragePreview" })
            {
                var go = ArcadeLobbyPhaseRuntime.FindGoByName(name);
                if (go == null)
                    continue;
                try
                {
                    if (string.Equals(name, "ClearCamera", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var c in go.GetComponentsInChildren<Camera>(true))
                        {
                            if (c != null && c != keep)
                                c.enabled = false;
                        }
                    }
                    else if (go.activeSelf)
                    {
                        go.SetActive(false);
                    }
                }
                catch { /* ignore */ }
            }
            ArcadeLobbyPhaseRuntime.lobbyBaselineCamerasMuted = true;
        }

        /// <summary>Restore ClearCamera after leave equipment / failed override</summary>
        public static void RestoreLobbyBaselineCameras()
        {
            try
            {
                EnsureClearCameraEnabled();
                if (ArcadeLobbyPhaseRuntime.lobbyBaselineCamerasMuted)
                    Plugin.logger.LogInfo("[ArcadeLobbyPhase] restored ClearCamera baseline");
            }
            catch { /* ignore */ }
            ArcadeLobbyPhaseRuntime.lobbyBaselineCamerasMuted = false;
        }

        internal static void ReleaseLootboxOverrideCamera()
        {
            ArcadeLobbyPhaseRuntime.cameraOverrideActive = false;
            try
            {
                FpsActorController fps = ResolveFpsController();
                if (fps != null)
                    fps.CancelOverrideCamera();
            }
            catch { /* ignore */ }
            RestoreLobbyBaselineCameras();

            var preview = ArcadeLobbyDropShell.ResolveLootboxPreview();
            if (preview != null && preview.activeSelf)
            {
                try { preview.SetActive(false); }
                catch { /* ignore */ }
            }
        }

        internal static bool IsPreviewCameraEnabled()
        {
            var go = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.PreviewCameraName);
            if (go == null || !go.activeInHierarchy)
                return false;
            try
            {
                foreach (var cam in go.GetComponentsInChildren<Camera>(true))
                {
                    if (cam != null && cam.enabled)
                        return true;
                }
            }
            catch { /* ignore */ }
            return false;
        }
    }
}

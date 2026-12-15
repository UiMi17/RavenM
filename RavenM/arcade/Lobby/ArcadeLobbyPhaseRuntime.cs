using System;
using Lua;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Shared lobby phase scene names, flags, and GO helpers
    /// </summary>
    public static class ArcadeLobbyPhaseRuntime
    {
        internal const string CategoryPanelName = "CategoryPanel";

        internal const string CategoryManagersName = "CategoryManagers";

        internal const string ShopMenuName = "ShopMenu";

        internal const string ShopMenuAlias = "Shop Menu";

        internal const string MapMenuName = "MapMenu";

        internal const string PickEquipmentName = "PickEquipmentTriggers";

        internal const string PickVehiclesName = "PickVehiclesTriggers";

        internal const string PickReinforcementName = "PickReinforcementTriggers";

        internal const string EquipmentManagerName = "EquipmentManager";

        internal const string VehicleManagerName = "VehicleManager";

        internal const string ReinforcementManagerName = "ReinfocementManager"; // official typo
        internal const string PreviewSceneName = "PreviewScene";
        internal const string PreviewCameraName = "PreviewCamera";
        internal const string TimelineBackgroundName = "TimelineBackground";
        internal const string VictoryPanelName = "VictoryPanel";
        internal const string GameOverSceneName = "GameOverScene";
        internal const string CombatLogName = "CombatLog";

        internal const float IntroForceTimeoutSec = 12f;

        internal static float lastIntroTickTime;
        internal static float introWaitStartTime;
        internal static bool loggedSkipTimeline;
        internal static bool loggedSkipWithLobby;
        internal static bool loggedIntroTimeout;
        internal static bool loggedTimelineCatchUp;
        internal static bool loggedDismissedEndOfRun;
        /// <summary>True after ClearCamera was muted behind an FPS override</summary>
        internal static bool lobbyBaselineCamerasMuted;
        internal static float nextViewportLogAt = -1f;
        /// <summary>True after a successful SetOverrideCamera</summary>
        internal static bool cameraOverrideActive;

        internal static void EnsureLobbyShellReady()
        {
            ActivateHierarchy(CategoryManagersName);
            SetActiveByName(VictoryPanelName, false);
            SetActiveByName(GameOverSceneName, false);
            try
            {
                if (CampaignState.HasActiveCampaign())
                    ArcadeLobbyPhaseApply.DismissEndOfRunUiIfSpurious(CampaignState.GetSaveData());
            }
            catch { /* ignore */ }
        }

        internal static bool IsShopMenuActive()
        {
            var go = ArcadeLuaFind.FindGoByNameOrAlias(ShopMenuName, ShopMenuAlias);
            return go != null && go.activeInHierarchy;
        }

        internal static void SetShopMenuActive(bool active)
        {
            var go = ArcadeLuaFind.FindGoByNameOrAlias(ShopMenuName, ShopMenuAlias);
            if (go == null)
            {
                var sb = ArcadeLuaFind.FindByBehaviour("ShopMenu");
                go = sb != null ? sb.gameObject : null;
            }
            if (go == null)
                return;
            if (active)
                ActivateHierarchy(go);
            if (go.activeSelf != active)
                go.SetActive(active);
        }

        internal static void ActivateHierarchy(string goName)
        {
            var go = FindGoByName(goName);
            if (go != null)
                ActivateHierarchy(go);
        }

        internal static void ActivateHierarchy(GameObject go)
        {
            ArcadeLuaFind.ActivateHierarchy(go);
        }

        internal static bool IsActiveByName(string goName)
        {
            var go = FindGoByName(goName);
            return go != null && go.activeInHierarchy;
        }

        internal static void SetActiveByName(string goName, bool active)
        {
            var go = FindGoByName(goName);
            if (go == null)
                return;
            if (active)
                ActivateHierarchy(go);
            if (go.activeSelf != active)
                go.SetActive(active);
        }

        internal static GameObject FindGoByName(string goName)
        {
            return ArcadeLuaFind.FindGoByNameOrAlias(goName);
        }
    }
}

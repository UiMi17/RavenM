using HarmonyLib;
using Ravenfield.Campaign;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Lock guest lobby CanvasGroups while campaign configure or meta sync is active
    /// </summary>
    public static class ArcadeLobbyUiGuard
    {
        static bool applied;
        static bool lockedMainMenu;

        static bool ShouldLock()
        {
            if (!ArcadeSession.IsNonHostClient())
                return false;

            if (ArcadeSession.MetaSyncActive
                && CampaignState.HasActiveCampaign()
                && ArcadeSession.SafeIsInLobbyScene())
                return true;

            if (ArcadeLobbyKeys.IsCampaignLobby()
                && GameManager.IsInMainMenu()
                && CampaignMenu.instance != null)
                return true;

            return false;
        }

        public static void Tick()
        {
            try { ArcadeLobbyPhaseApply.TickGuestIntro(); }
            catch { /* ignore */ }

            try { ArcadeDropSync.TickGuestVehicleAuthority(); }
            catch { /* ignore */ }
            try { ArcadeDropSync.TickHostCarouselAuthority(); }
            catch { /* ignore */ }

            if (!ShouldLock())
            {
                if (applied)
                    Reset();
                return;
            }

            Apply();
        }

        public static void Apply()
        {
            lockedMainMenu = GameManager.IsInMainMenu();
            foreach (var cg in Resources.FindObjectsOfTypeAll<CanvasGroup>())
            {
                if (cg == null || cg.gameObject == null || !cg.gameObject.scene.IsValid())
                    continue;
                if (!cg.gameObject.activeInHierarchy)
                    continue;
                cg.interactable = false;
                cg.blocksRaycasts = false;
            }
            applied = true;
        }

        public static void Reset()
        {
            if (lockedMainMenu && GameManager.IsInMainMenu())
            {
                foreach (var cg in Resources.FindObjectsOfTypeAll<CanvasGroup>())
                {
                    if (cg == null || cg.gameObject == null || !cg.gameObject.activeInHierarchy)
                        continue;
                    cg.interactable = true;
                    cg.blocksRaycasts = true;
                }
            }
            lockedMainMenu = false;
            applied = false;
        }
    }

    [HarmonyPatch(typeof(IngameNetManager), "FixedUpdate")]
    public class ArcadeLobbyUiGuardTickPatch
    {
        static void Postfix()
        {
            ArcadeLobbyUiGuard.Tick();
        }
    }
}

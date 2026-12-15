using System;
using Lua;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Apply host lobby UI phases on guests
    /// </summary>
    public static class ArcadeLobbyPhaseApply
    {
        public static void ResetIntroTickState() => ArcadeLobbyIntro.ResetIntroTickState();
        public static void LogViewportState(string tag) => ArcadeLobbyCameras.LogViewportState(tag);
        public static bool BindLootboxDropCamera(GameObject lootboxPreview = null) => ArcadeLobbyCameras.BindLootboxDropCamera(lootboxPreview);
        public static bool EnsureEquipmentCinematicView(GameObject lootboxPreview = null) => ArcadeLobbyCameras.EnsureEquipmentCinematicView(lootboxPreview);
        public static void RestoreLobbyBaselineCameras() => ArcadeLobbyCameras.RestoreLobbyBaselineCameras();
        public static void EnsureDropPreviewVisible() => ArcadeLobbyDropShell.EnsureDropPreviewVisible();
        public static void EnsureDropCinematicActive() => ArcadeLobbyDropShell.EnsureDropCinematicActive();
        public static void ActivateHierarchyExceptLootboxRoots(GameObject go) => ArcadeLobbyDropShell.ActivateHierarchyExceptLootboxRoots(go);
        public static bool IsUnderLootboxCinematic(Transform t) => ArcadeLobbyDropShell.IsUnderLootboxCinematic(t);
        public static void TickPendingHeliDrop() => ArcadeLobbyDropShell.TickPendingHeliDrop();
        public static void TickGuestIntro() => ArcadeLobbyIntro.TickGuestIntro();
        public static void ForceGuestIntroEndState() => ArcadeLobbyIntro.ForceGuestIntroEndState();

        public static byte CaptureHostPhase(SaveData save)
        {
            if (HasShoppedFlag(save))
                return ArcadeSession.LobbyPhaseMap;

            if (ShouldTreatAsShop(save) || ShouldKeepStickyShop(save))
                return ArcadeSession.LobbyPhaseShop;

            if (ArcadeSession.LobbyCategoryPicked
                && ArcadeSession.LastLobbyUiPhase >= ArcadeSession.LobbyPhaseEquipment
                && ArcadeSession.LastLobbyUiPhase <= ArcadeSession.LobbyPhaseReinforcements)
                return ArcadeSession.LastLobbyUiPhase;

            if (!ArcadeSession.SafeIsInLobbyScene())
            {
                if (ShouldKeepStickyShop(save))
                    return ArcadeSession.LobbyPhaseShop;
                return ArcadeSession.LobbyPhasePicker;
            }

            if (IsCombatLogActive() || IsAwaitingCombatLog(save))
                return ArcadeSession.LobbyPhasePicker;

            if (ArcadeLobbyPhaseRuntime.IsActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName) && ArcadeMapSync.HasRolledMaps(save))
                return ArcadeSession.LobbyPhaseMap;

            return ArcadeSession.LobbyPhasePicker;
        }

        public static void Apply(byte phase, SaveData save)
        {
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;

            DismissEndOfRunUiIfSpurious(save);

            if (HasShoppedFlag(save))
                phase = ArcadeSession.LobbyPhaseMap;
            else if (ShouldKeepStickyShop(save) || ShouldTreatAsShop(save))
            {
                phase = ArcadeSession.LobbyPhaseShop;
            }
            else if (ArcadeSession.PostBattleResultsPending || IsAwaitingCombatLog(save) || IsCombatLogActive())
            {
                if (phase == ArcadeSession.LobbyPhaseShop || phase == ArcadeSession.LobbyPhaseMap)
                    phase = ArcadeSession.LobbyPhasePicker;
            }
            else if (phase == ArcadeSession.LobbyPhasePicker)
            {
            }
            else if (phase >= ArcadeSession.LobbyPhaseEquipment
                && phase <= ArcadeSession.LobbyPhaseReinforcements)
            {
            }
            else if (phase == ArcadeSession.LobbyPhaseShop)
            {
                if (!ShouldKeepStickyShop(save) && !HasRolledFlag(save))
                    phase = ArcadeSession.LobbyPhasePicker;
            }

            bool alreadyFully = phase == ArcadeSession.LastFullyAppliedLobbyUiPhase;
            if (phase == ArcadeSession.LastAppliedLobbyUiPhase && alreadyFully)
                return;

            Plugin.logger.LogInfo(
                $"[ArcadeLobbyPhase] apply phase={phase} (was={ArcadeSession.LastAppliedLobbyUiPhase} " +
                $"full={ArcadeSession.LastFullyAppliedLobbyUiPhase} intro={ArcadeSession.IntroFullyApplied})");

            ArcadeSession.AllowTriggerCascade = true;
            try
            {
                switch (phase)
                {
                    case ArcadeSession.LobbyPhaseShop:
                        ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.CategoryPanelName, false);
                        ArcadeLobbyCameras.ReleaseLootboxOverrideCamera();
                        ArcadeLobbyPhaseRuntime.SetShopMenuActive(true);
                        SetShopCanvasMuted(false);
                        ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName, false);
                        ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.TimelineBackgroundName, false);
                        break;
                    case ArcadeSession.LobbyPhaseMap:
                        ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.CategoryPanelName, false);
                        ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.TimelineBackgroundName, false);
                        if (!ArcadeShopSync.HasSuccessfulRebuild
                            && HasRolledFlag(save)
                            && ArcadeShopSync.HasSavedShop(save)
                            && !HasShoppedFlag(save))
                        {
                            ArcadeLobbyPhaseRuntime.SetShopMenuActive(true);
                            SetShopCanvasMuted(false);
                            ArcadeShopSync.RebuildFromSave(save);
                        }
                        if (!ArcadeMapSync.HasRolledMaps(save))
                        {
                            ArcadeLobbyPhaseRuntime.SetShopMenuActive(true);
                            SetShopCanvasMuted(true);
                            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName, false);
                            Plugin.logger.LogInfo(
                                "[ArcadeLobbyPhase] Map phase deferred — waiting for RolledMaps (shop muted)");
                        }
                        else
                        {
                            ArcadeLobbyPhaseRuntime.SetShopMenuActive(false);
                            SetShopCanvasMuted(false);
                            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName, true);
                            ArcadeMapSync.RebuildFromSave(save);
                        }
                        break;
                    case ArcadeSession.LobbyPhaseEquipment:
                        ArcadeLobbyDropShell.ApplyCategoryDrop(ArcadeLobbyPhaseRuntime.PickEquipmentName, ArcadeLobbyPhaseRuntime.EquipmentManagerName);
                        break;
                    case ArcadeSession.LobbyPhaseVehicle:
                        ArcadeLobbyDropShell.ApplyCategoryDrop(ArcadeLobbyPhaseRuntime.PickVehiclesName, ArcadeLobbyPhaseRuntime.VehicleManagerName);
                        break;
                    case ArcadeSession.LobbyPhaseReinforcements:
                        ArcadeLobbyDropShell.ApplyCategoryDrop(ArcadeLobbyPhaseRuntime.PickReinforcementName, ArcadeLobbyPhaseRuntime.ReinforcementManagerName);
                        break;
                    case ArcadeSession.LobbyPhasePicker:
                    default:
                        if (ShouldKeepStickyShop(save))
                        {
                            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.CategoryPanelName, false);
                            ArcadeLobbyPhaseRuntime.SetShopMenuActive(true);
                            SetShopCanvasMuted(false);
                            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName, false);
                            phase = ArcadeSession.LobbyPhaseShop;
                            break;
                        }
                        ArcadeLobbyPhaseRuntime.EnsureLobbyShellReady();
                        ArcadeLobbyPhaseRuntime.SetShopMenuActive(false);
                        ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName, false);
                        if (ArcadeSession.PostBattleResultsPending || IsCombatLogUiActive())
                            break;
                        ArcadeLobbyIntro.DismissCombatLogIfActive();
                        ArcadeLobbyIntro.TryForceIntroEndAfterTimeout();
                        break;
                }
            }
            finally
            {
                ArcadeSession.AllowTriggerCascade = false;
            }

            ArcadeSession.LastAppliedLobbyUiPhase = phase;
            ArcadeSession.LastLobbyUiPhase = phase;
            if (phase >= ArcadeSession.LobbyPhaseEquipment && phase <= ArcadeSession.LobbyPhaseReinforcements)
                ArcadeSession.LobbyCategoryPicked = true;
            else if (phase == ArcadeSession.LobbyPhasePicker
                || phase == ArcadeSession.LobbyPhaseShop
                || phase == ArcadeSession.LobbyPhaseMap)
            {
                ArcadeSession.LobbyCategoryPicked = false;
                ArcadeLobbyPhaseRuntime.nextViewportLogAt = -1f;
                ArcadeLobbyPhaseRuntime.cameraOverrideActive = false;
                ArcadeLobbyCameras.RestoreLobbyBaselineCameras();
            }

            if (PhaseReady(phase))
            {
                ArcadeSession.LastFullyAppliedLobbyUiPhase = phase;
                if (phase == ArcadeSession.LobbyPhasePicker)
                    ArcadeSession.IntroFullyApplied = true;
            }
        }

        internal static bool PhaseReady(byte phase)
        {
            switch (phase)
            {
                case ArcadeSession.LobbyPhasePicker:
                    return IsCategoryPanelReady();
                case ArcadeSession.LobbyPhaseEquipment:
                    return ArcadeLobbyDropShell.IsDropShellReady(ArcadeLobbyPhaseRuntime.EquipmentManagerName);
                case ArcadeSession.LobbyPhaseVehicle:
                    return ArcadeLobbyDropShell.IsDropShellReady(ArcadeLobbyPhaseRuntime.VehicleManagerName);
                case ArcadeSession.LobbyPhaseReinforcements:
                    return ArcadeLobbyDropShell.IsDropShellReady(ArcadeLobbyPhaseRuntime.ReinforcementManagerName);
                case ArcadeSession.LobbyPhaseShop:
                    return ArcadeLobbyPhaseRuntime.IsShopMenuActive();
                case ArcadeSession.LobbyPhaseMap:
                    return ArcadeMapSync.HasRolledMaps(CampaignState.HasActiveCampaign()
                            ? CampaignState.GetSaveData()
                            : null)
                        && ArcadeLobbyPhaseRuntime.IsActiveByName(ArcadeLobbyPhaseRuntime.MapMenuName);
                default:
                    return true;
            }
        }

        internal static bool IsCategoryPanelReady()
        {
            var panel = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.CategoryPanelName);
            if (panel == null)
            {
                var lobby = ArcadeLuaFind.FindByBehaviour("ArcadeLobby");
                panel = ArcadeLuaFind.ResolveNamedTarget(lobby, "CategoryPanel");
            }
            if (panel == null || !panel.activeInHierarchy)
                return false;
            var group = panel.GetComponent<CanvasGroup>();
            return group == null || group.alpha > 0.5f;
        }

        internal static bool ShouldTreatAsShop(SaveData save)
        {
            if (!HasRolledFlag(save) || !ArcadeShopSync.HasSavedShop(save))
                return false;
            try
            {
                var unsaved = save.GetWeaponEntryArray("UnsavedWeapons");
                if (unsaved != null && unsaved.Length > 0)
                    return false;
            }
            catch { /* treat as empty */ }
            return true;
        }

        internal static bool HasShoppedFlag(SaveData save)
        {
            try
            {
                return save != null && save.HasBool("HasShopped") && save.GetBool("HasShopped");
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Keep shop across BeginGame (HasRolled cleared) and Map-deferred until HasShopped / MissionStart
        /// </summary>
        internal static bool ShouldKeepStickyShop(SaveData save)
        {
            if (save == null || ArcadeSession.PostBattleResultsPending)
                return false;
            if (HasShoppedFlag(save))
                return false;
            if (!ArcadeShopSync.HasSavedShop(save))
                return false;
            if (HasRolledFlag(save))
                return true;
            if (ArcadeLobbyPhaseRuntime.IsShopMenuActive())
                return true;
            if (ArcadeSession.LastFullyAppliedLobbyUiPhase == ArcadeSession.LobbyPhaseShop
                || ArcadeSession.LastLobbyUiPhase == ArcadeSession.LobbyPhaseShop
                || ArcadeSession.LastAppliedLobbyUiPhase == ArcadeSession.LobbyPhaseShop)
                return true;
            return false;
        }

        internal static bool IsMidCampaign(SaveData save)
        {
            if (save == null)
                return false;
            try
            {
                if (save.HasBool("ArcadeVictory") && save.GetBool("ArcadeVictory"))
                    return false;
                int reinf = save.HasInteger("Reinforcements") ? save.GetInteger("Reinforcements") : 0;
                if (reinf <= 0)
                    return false;
                int round = save.HasInteger("CurrentRound") ? save.GetInteger("CurrentRound") : 0;
                int roundAmount = 9;
                if (save.HasFloat("RoundNr"))
                    roundAmount = Mathf.Max(1, Mathf.RoundToInt(save.GetFloat("RoundNr")));
                return round > 0 && round <= roundAmount;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Guest: kill false GameOver / zero Campaign Results when host save is still mid-campaign
        /// </summary>
        public static void DismissEndOfRunUiIfSpurious(SaveData save)
        {
            if (!ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.PostBattleResultsPending)
                return;
            if (!IsMidCampaign(save))
                return;

            bool dismissed = false;

            foreach (var name in new[]
                     {
                         ArcadeLobbyPhaseRuntime.GameOverSceneName,
                         "GameOver",
                         ArcadeLobbyPhaseRuntime.VictoryPanelName,
                         "CampaignResult",
                         "Campaign Results",
                     })
            {
                var go = ArcadeLobbyPhaseRuntime.FindGoByName(name);
                if (go == null || !go.activeInHierarchy)
                    continue;
                go.SetActive(false);
                dismissed = true;
            }

            var gameOverSb = ArcadeLuaFind.FindByBehaviour("GameOverSequence");
            if (gameOverSb != null)
            {
                try { gameOverSb.StopAllCoroutines(); }
                catch { /* ignore */ }
                var scene = ArcadeLuaFind.ResolveNamedTarget(gameOverSb, "Scene");
                if (scene != null && scene.activeSelf)
                {
                    scene.SetActive(false);
                    dismissed = true;
                }
                var cg = gameOverSb.GetComponent<CanvasGroup>();
                if (cg != null && cg.alpha > 0.01f)
                {
                    cg.alpha = 0f;
                    dismissed = true;
                }
                if (gameOverSb.gameObject.activeInHierarchy)
                {
                }
            }

            var campaignResult = ArcadeLuaFind.FindByBehaviour("CampaignResult")
                ?? ArcadeLuaFind.FindWithMethod("ShowCampaignResults");
            if (campaignResult != null)
            {
                try { campaignResult.StopAllCoroutines(); }
                catch { /* ignore */ }
                var panel = ArcadeLuaFind.ResolveNamedTarget(campaignResult, "VictoryPanel");
                if (panel != null && panel.activeSelf)
                {
                    panel.SetActive(false);
                    dismissed = true;
                }
                var canvasGo = ArcadeLuaFind.ResolveNamedTarget(campaignResult, "CanvasGroup");
                if (canvasGo != null)
                {
                    if (canvasGo.activeSelf)
                    {
                        canvasGo.SetActive(false);
                        dismissed = true;
                    }
                    var cg = canvasGo.GetComponent<CanvasGroup>()
                        ?? campaignResult.GetComponent<CanvasGroup>();
                    if (cg != null && cg.alpha > 0.01f)
                    {
                        cg.alpha = 0f;
                        dismissed = true;
                    }
                }
                var exitBtn = ArcadeLuaFind.ResolveNamedTarget(campaignResult, "ExitBtn")
                    ?? ArcadeLuaFind.ResolveNamedTarget(campaignResult, "ExitButton");
                if (exitBtn != null && exitBtn.activeSelf)
                {
                    exitBtn.SetActive(false);
                    dismissed = true;
                }
            }

            if (dismissed && !ArcadeLobbyPhaseRuntime.loggedDismissedEndOfRun)
            {
                ArcadeLobbyPhaseRuntime.loggedDismissedEndOfRun = true;
                Plugin.logger.LogInfo(
                    "[ArcadeLobbyPhase] dismissed spurious GameOver/CampaignResult (mid-campaign)");
                ArcadeLobbyPhaseRuntime.ActivateHierarchy(ArcadeLobbyPhaseRuntime.CategoryManagersName);
            }
        }

        internal static void SetShopCanvasMuted(bool muted)
        {
            try
            {
                var shop = ArcadeLuaFind.FindByBehaviour("ShopMenu")
                    ?? ArcadeLuaFind.FindWithMethod("SetupShop");
                if (shop == null)
                    return;
                var cgGo = ArcadeLuaFind.ResolveNamedTarget(shop, "CanvasGroup");
                var cg = cgGo != null
                    ? cgGo.GetComponent<CanvasGroup>()
                    : shop.GetComponentInChildren<CanvasGroup>(true);
                if (cg == null)
                    return;
                if (muted)
                {
                    cg.alpha = 0f;
                    cg.interactable = false;
                    cg.blocksRaycasts = false;
                }
                else
                {
                    cg.alpha = 1f;
                    cg.interactable = true;
                    cg.blocksRaycasts = true;
                }
            }
            catch { /* best-effort */ }
        }

        internal static bool HasRolledFlag(SaveData save)
        {
            try
            {
                return save != null && save.HasBool("HasRolled") && save.GetBool("HasRolled");
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Post-battle before Combat Log CONTINUE: HasSeenCombatLog false and not yet rolled shop
        /// </summary>
        internal static bool IsAwaitingCombatLog(SaveData save)
        {
            if (ArcadeSession.PostBattleResultsPending)
                return true;
            try
            {
                if (save == null)
                    return false;
                bool seen = save.HasBool("HasSeenCombatLog") && save.GetBool("HasSeenCombatLog");
                if (seen)
                    return false;
                int round = save.HasInteger("CurrentRound") ? save.GetInteger("CurrentRound") : 0;
                return round > 1 && !HasRolledFlag(save);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsCombatLogUiActive()
        {
            var go = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.CombatLogName);
            if (go == null)
            {
                var behaviour = ArcadeLuaFind.FindByBehaviour("CombatLog");
                if (behaviour != null)
                    go = behaviour.gameObject;
            }
            if (go == null || !go.activeInHierarchy)
                return false;
            try
            {
                var cg = go.GetComponentInChildren<CanvasGroup>(true);
                if (cg != null && cg.alpha < 0.05f)
                    return false;
            }
            catch { /* treat as active */ }
            return true;
        }

        internal static bool IsCombatLogActive() => IsCombatLogUiActive();
    }
}

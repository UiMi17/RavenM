using System;
using Lua;
using Ravenfield.Campaign;
using Ravenfield.Trigger;
using UnityEngine;

namespace RavenM.Arcade
{
    /// <summary>
    /// Guest intro timeline skip, timeout, and force-end
    /// </summary>
    public static class ArcadeLobbyIntro
    {
        public static void ResetIntroTickState()
        {
            ArcadeLobbyPhaseRuntime.lastIntroTickTime = 0f;
            ArcadeLobbyPhaseRuntime.introWaitStartTime = 0f;
            ArcadeLobbyPhaseRuntime.loggedSkipTimeline = false;
            ArcadeLobbyPhaseRuntime.loggedSkipWithLobby = false;
            ArcadeLobbyPhaseRuntime.loggedIntroTimeout = false;
            ArcadeLobbyPhaseRuntime.loggedTimelineCatchUp = false;
            ArcadeLobbyPhaseRuntime.loggedDismissedEndOfRun = false;
            ArcadeLobbyPhaseRuntime.nextViewportLogAt = -1f;
            ArcadeLobbyPhaseRuntime.cameraOverrideActive = false;
            ArcadeLobbyPhaseRuntime.lobbyBaselineCamerasMuted = false;
        }

        /// <summary>
        /// Guest tick: allow official intro cinematic; force CategoryPicker only after timeout
        /// </summary>
        public static void TickGuestIntro()
        {
            ArcadeLobbyDropShell.TickPendingHeliDrop();

            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.IntroFullyApplied)
                return;
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;
            if (ArcadeSession.PostBattleResultsPending || ArcadeLobbyPhaseApply.IsCombatLogUiActive())
            {
                try
                {
                    if (CampaignState.HasActiveCampaign())
                        ArcadeSession.TryClearPostBattlePending(CampaignState.GetSaveData());
                }
                catch { /* ignore */ }
                return;
            }
            if (Time.unscaledTime - ArcadeLobbyPhaseRuntime.lastIntroTickTime < 0.5f)
                return;
            ArcadeLobbyPhaseRuntime.lastIntroTickTime = Time.unscaledTime;

            if (ArcadeLobbyPhaseRuntime.introWaitStartTime <= 0f)
                ArcadeLobbyPhaseRuntime.introWaitStartTime = Time.unscaledTime;

            ArcadeLobbyPhaseRuntime.EnsureLobbyShellReady();
            DismissCombatLogIfActive();
            TryForceIntroEndAfterTimeout();

            if (ArcadeLobbyPhaseApply.IsCategoryPanelReady())
            {
                MarkIntroReady("guest tick");
                try
                {
                    if (CampaignState.HasActiveCampaign())
                        ArcadeSession.TryClearPostBattlePending(CampaignState.GetSaveData());
                }
                catch { /* ignore */ }
            }
        }

        internal static void TryForceIntroEndAfterTimeout()
        {
            if (ArcadeSession.IntroFullyApplied)
                return;
            if (ArcadeLobbyPhaseApply.IsCategoryPanelReady())
            {
                MarkIntroReady("panel ready");
                return;
            }

            if (ArcadeLobbyPhaseRuntime.introWaitStartTime <= 0f)
                ArcadeLobbyPhaseRuntime.introWaitStartTime = Time.unscaledTime;

            if (Time.unscaledTime - ArcadeLobbyPhaseRuntime.introWaitStartTime < ArcadeLobbyPhaseRuntime.IntroForceTimeoutSec)
                return;

            if (!ArcadeLobbyPhaseRuntime.loggedIntroTimeout)
            {
                ArcadeLobbyPhaseRuntime.loggedIntroTimeout = true;
                Plugin.logger.LogInfo(
                    $"[ArcadeLobbyPhase] intro timeout {ArcadeLobbyPhaseRuntime.IntroForceTimeoutSec}s — forcing picker");
            }
            ForceGuestIntroEndState();
            if (ArcadeLobbyPhaseApply.IsCategoryPanelReady())
                MarkIntroReady("timeout force");
        }

        internal static void MarkIntroReady(string reason)
        {
            ArcadeSession.IntroFullyApplied = true;
            if (ArcadeSession.LastFullyAppliedLobbyUiPhase == 255
                || ArcadeSession.LastLobbyUiPhase == ArcadeSession.LobbyPhasePicker)
            {
                ArcadeSession.LastFullyAppliedLobbyUiPhase = ArcadeSession.LobbyPhasePicker;
                ArcadeSession.LastAppliedLobbyUiPhase = ArcadeSession.LobbyPhasePicker;
                ArcadeSession.LastLobbyUiPhase = ArcadeSession.LobbyPhasePicker;
                ArcadeSession.LobbyCategoryPicked = false;
            }
            TryTimelineProgressCatchUp();
            Plugin.logger.LogInfo($"[ArcadeLobbyPhase] intro ready ({reason})");
        }

        /// <summary>
        /// Guest picker: hide stray Combat Log if RoundAnimation falsely fired show combat results
        /// </summary>
        internal static void DismissCombatLogIfActive()
        {
            if (!ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.LobbyCategoryPicked)
                return;
            if (ArcadeSession.PostBattleResultsPending)
                return;

            var go = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.CombatLogName);
            if (go == null)
            {
                var behaviour = ArcadeLuaFind.FindByBehaviour("CombatLog");
                if (behaviour != null)
                    go = behaviour.gameObject;
            }
            if (go == null || !go.activeInHierarchy)
                return;

            Plugin.logger.LogInfo("[ArcadeLobbyPhase] dismissing active CombatLog during picker");
            go.SetActive(false);
        }

        /// <summary>
        /// Ensure Timeline FadeInTimeline + PlayProgress ran (jeep strip)
        /// </summary>
        internal static void TryTimelineProgressCatchUp()
        {
            if (ArcadeLobbyPhaseRuntime.loggedTimelineCatchUp || !ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.LobbyCategoryPicked)
                return;

            var timeline = ArcadeLuaFind.FindByBehaviour("Timeline")
                ?? ArcadeLuaFind.FindWithMethod("PlayProgress");
            if (timeline == null || !ArcadeLuaFind.SafeHasMethod(timeline, "PlayProgress"))
                return;

            ArcadeLobbyPhaseRuntime.loggedTimelineCatchUp = true;
            try
            {
                ArcadeLuaFind.ActivateHierarchy(timeline.gameObject);
                int round = 1;
                try
                {
                    if (CampaignState.HasActiveCampaign())
                    {
                        var save = CampaignState.GetSaveData();
                        if (save != null && save.HasInteger("CurrentRound"))
                            round = Math.Max(1, save.GetInteger("CurrentRound"));
                    }
                }
                catch { /* default round 1 */ }

                if (ArcadeLuaFind.SafeHasMethod(timeline, "FadeInTimeline"))
                    timeline.Call("FadeInTimeline", new object[] { round });
                timeline.Call("PlayProgress", Array.Empty<object>());
                Plugin.logger.LogInfo(
                    $"[ArcadeLobbyPhase] timeline catch-up PlayProgress round={round} go={timeline.gameObject.name}");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeLobbyPhase] timeline catch-up: {ex.Message}");
            }
        }

        /// <summary>
        /// Timeout fallback: jump to CategoryPicker end-state if RoundAnimation never finishes
        /// </summary>
        public static void ForceGuestIntroEndState()
        {
            if (!ArcadeSession.IsNonHostClient())
                return;
            SkipIntroTimelineForGuest();
        }

        /// <summary>
        /// Apply SkippedTimeline end-state: CategoryManagers + CategoryPanel (timeout / stuck only)
        /// </summary>
        internal static void SkipIntroTimelineForGuest()
        {
            if (!ArcadeSession.IsNonHostClient())
                return;

            ArcadeLobbyPhaseRuntime.EnsureLobbyShellReady();
            ArcadeLobbyPhaseRuntime.SetActiveByName(ArcadeLobbyPhaseRuntime.TimelineBackgroundName, false);

            var lobby = ArcadeLuaFind.FindByBehaviour("ArcadeLobby")
                ?? ArcadeLuaFind.FindWithMethod("SkipTimeline");
            if (lobby == null)
            {
                var go = ArcadeLuaFind.FindGoByNameOrAlias("ArcadeLobbyLua", "ArcadeLobby");
                if (go != null)
                    lobby = go.GetComponent<ScriptedBehaviour>()
                        ?? go.GetComponentInChildren<ScriptedBehaviour>(true);
            }

            if (lobby != null)
            {
                try { lobby.StopAllCoroutines(); }
                catch { /* ignore */ }

                var timelineGo = ArcadeLuaFind.ResolveNamedTarget(lobby, "Timeline");
                if (timelineGo != null)
                {
                    foreach (var sb in timelineGo.GetComponentsInChildren<ScriptedBehaviour>(true))
                    {
                        try { sb.StopAllCoroutines(); }
                        catch { /* ignore */ }
                    }
                }
            }

            var managers = ArcadeLuaFind.ResolveNamedTarget(lobby, "CategoryManagers")
                ?? ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.CategoryManagersName);
            if (managers != null)
                ArcadeLobbyPhaseRuntime.ActivateHierarchy(managers);

            ForceCategoryPanelVisible();
            TryTimelineProgressCatchUp();

            if (!ArcadeSession.LobbyCategoryPicked)
            {
                foreach (var name in new[] { "LootboxPreview", "LootBoxPreview", "Lootbox_DropAvatar", "BoxDropPreview" })
                {
                    var go = ArcadeLobbyPhaseRuntime.FindGoByName(name);
                    if (go != null && go.activeSelf)
                        go.SetActive(false);
                }
            }

            if (lobby != null && !ArcadeLobbyPhaseRuntime.loggedSkipWithLobby)
            {
                ArcadeLobbyPhaseRuntime.loggedSkipWithLobby = true;
                ArcadeLobbyPhaseRuntime.loggedSkipTimeline = true;
                Plugin.logger.LogInfo(
                    $"[ArcadeLobbyPhase] guest intro end-state lobby=True managers={managers != null}");
            }
            else if (!ArcadeLobbyPhaseRuntime.loggedSkipTimeline)
            {
                ArcadeLobbyPhaseRuntime.loggedSkipTimeline = true;
                Plugin.logger.LogInfo(
                    $"[ArcadeLobbyPhase] guest intro end-state lobby=False managers={managers != null}");
            }
        }

        internal static void ForceCategoryPanelVisible()
        {
            var panel = ArcadeLobbyPhaseRuntime.FindGoByName(ArcadeLobbyPhaseRuntime.CategoryPanelName);
            if (panel == null)
            {
                var lobby = ArcadeLuaFind.FindByBehaviour("ArcadeLobby");
                panel = ArcadeLuaFind.ResolveNamedTarget(lobby, "CategoryPanel");
            }
            if (panel == null)
                return;

            ArcadeLobbyPhaseRuntime.ActivateHierarchy(panel);
            if (!panel.activeSelf)
                panel.SetActive(true);

            var group = panel.GetComponent<CanvasGroup>();
            if (group != null)
                group.alpha = 1f;

            var fadeable = panel.GetComponent<FadeableCanvasGroup>();
            if (fadeable != null)
            {
                try { fadeable.FadeIn(0.01f); }
                catch { /* alpha already forced */ }
            }
        }
    }
}

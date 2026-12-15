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
    /// Host reinforcement roll visuals and AddForces
    /// </summary>
    public static class ArcadeDropReinforcements
    {
        public static void TryApplyReinforcementRoll(SaveData save)
        {
            if (!ArcadeSession.SafeIsInLobbyScene())
                return;
            if (!ArcadeSession.IsNonHostClient())
                return;
            if (save == null)
                return;
            if (ArcadeSession.LastLobbyUiPhase != ArcadeSession.LobbyPhaseReinforcements
                && ArcadeSession.LastAppliedLobbyUiPhase != ArcadeSession.LobbyPhaseReinforcements)
                return;

            int unsaved = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.UnsavedReinforcementsKey, 0);
            int total = ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.ReinforcementsKey, 0);

            if (unsaved == 1 || unsaved == 2 || unsaved == 4)
            {
                if (unsaved == ArcadeDropRuntime.lastUnsavedReinforcements)
                {
                    if (ArcadeDropRuntime.lastReinforcementsTotal == int.MinValue)
                        ArcadeDropRuntime.lastReinforcementsTotal = total;
                    return;
                }

                int strength = UnsavedToStrength(unsaved);
                if (!PlayReinforcementStrength(strength))
                    return;

                ArcadeDropRuntime.lastUnsavedReinforcements = unsaved;
                if (ArcadeDropRuntime.lastReinforcementsTotal == int.MinValue)
                    ArcadeDropRuntime.lastReinforcementsTotal = total;
                Plugin.logger.LogInfo($"[ArcadeDropSync] reinf strength={strength} unsaved={unsaved}");
                return;
            }

            if (unsaved == 0
                && ArcadeDropRuntime.lastReinforcementsTotal != int.MinValue
                && total > ArcadeDropRuntime.lastReinforcementsTotal)
            {
                int delta = total - ArcadeDropRuntime.lastReinforcementsTotal;
                if (PlayReinforcementAddForces(save, total, delta))
                {
                    ArcadeDropRuntime.lastUnsavedReinforcements = 0;
                    ArcadeDropRuntime.lastReinforcementsTotal = total;
                    Plugin.logger.LogInfo($"[ArcadeDropSync] AddForces delta={delta} total={total}");
                }
                return;
            }

            if (ArcadeDropRuntime.lastReinforcementsTotal == int.MinValue)
                ArcadeDropRuntime.lastReinforcementsTotal = total;
            if (unsaved == 0)
                ArcadeDropRuntime.lastUnsavedReinforcements = 0;
        }

        /// <summary>
        /// Play reinforcement strength visuals for a fixed strength value
        /// </summary>
        internal static bool PlayReinforcementStrength(int strength)
        {
            if (strength < 1 || strength > 3)
                return false;

            EnsureReinforcementShellActive();

            var reinf = ArcadeLuaFind.FindByBehaviour("ReinforcementsCategory")
                ?? ArcadeLuaFind.FindWithMethod("Randomize")
                ?? ArcadeLuaFind.FindWithMethod("SetIndicatorMod");

            if (reinf == null)
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] reinf shell not ready");
                return false;
            }

            bool prevRebuild = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                ArcadeLuaFind.ActivateHierarchy(reinf.gameObject);

                HideStrengthTexts(reinf);

                ArcadeLuaFind.SetSelfNumber(reinf, "signalStrength", strength);
                ArcadeLuaFind.SetSelfNumber(reinf, "indicatorMod", 0.5);
                ArcadeLuaFind.SetSelfBool(reinf, "hasShownButtons", ArcadeDropRuntime.reinfButtonsShown);

                if (ArcadeLuaFind.SafeHasMethod(reinf, "SetIndicatorMod"))
                {
                    try { reinf.Call("SetIndicatorMod", Array.Empty<object>()); }
                    catch (Exception ex) { Plugin.logger.LogWarning($"[ArcadeDropSync] SetIndicatorMod: {ex.Message}"); }
                }

                ApplyRadioVisuals(reinf, strength);
                PlayRadioSound(reinf, strength);

                try
                {
                    reinf.StartCoroutine(DynValue.NewString("ShowStrengthText"));
                }
                catch (Exception ex)
                {
                    Plugin.logger.LogWarning($"[ArcadeDropSync] ShowStrengthText: {ex.Message}");
                    ShowStrengthTextImmediate(reinf, strength);
                }

                ArcadeDropRuntime.reinfButtonsShown = true;
                return true;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] reinf strength failed: {ex.Message}");
                return false;
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prevRebuild;
            }
        }

        /// <summary>
        /// Rewind Reinforcements then Call AddForces for the host delta
        /// </summary>
        internal static bool PlayReinforcementAddForces(SaveData save, int newTotal, int delta)
        {
            if (delta <= 0 || save == null)
                return false;

            var counter = ArcadeLuaFind.FindByBehaviour("ReinforcementsCounter")
                ?? ArcadeLuaFind.FindWithMethod("AddForces");

            if (counter == null || !ArcadeLuaFind.SafeHasMethod(counter, "AddForces"))
            {
                Plugin.logger.LogInfo("[ArcadeDropSync] ReinforcementsCounter not ready");
                return false;
            }

            bool prevRebuild = ArcadeSession.AllowHostUiRebuild;
            ArcadeSession.AllowHostUiRebuild = true;
            try
            {
                ArcadeLuaFind.ActivateHierarchy(counter.gameObject);

                save.StoreInteger(ArcadeDropRuntime.ReinforcementsKey, newTotal - delta);
                counter.Call("AddForces", new object[] { delta });

                if (ArcadeDropRuntime.SafeGetInt(save, ArcadeDropRuntime.ReinforcementsKey, newTotal) != newTotal)
                    save.StoreInteger(ArcadeDropRuntime.ReinforcementsKey, newTotal);

                var reinf = ArcadeLuaFind.FindByBehaviour("ReinforcementsCategory")
                    ?? ArcadeLuaFind.FindWithMethod("Randomize");
                if (reinf != null)
                {
                    var livesGo = ArcadeLuaFind.ResolveNamedTarget(reinf, "LivesRemainingText");
                    if (livesGo != null)
                    {
                        var text = livesGo.GetComponent<UnityEngine.UI.Text>();
                        if (text != null)
                            text.text = newTotal.ToString();
                    }
                }

                return true;
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] AddForces failed: {ex.Message}");
                try { save.StoreInteger(ArcadeDropRuntime.ReinforcementsKey, newTotal); }
                catch { /* ignore */ }
                return false;
            }
            finally
            {
                ArcadeSession.AllowHostUiRebuild = prevRebuild;
            }
        }

        internal static void ApplyRadioVisuals(ScriptedBehaviour reinf, int strength)
        {
            try
            {
                var scopeGo = ArcadeLuaFind.ResolveNamedTarget(reinf, "OscilloscopeObject");
                if (scopeGo != null)
                {
                    var mr = scopeGo.GetComponent<MeshRenderer>();
                    if (mr != null)
                    {
                        Material[] mats = mr.materials;
                        if (mats != null && mats.Length > 2 && mats[2] != null)
                        {
                            Color emission;
                            if (strength == 1)
                                emission = new Color(2f, 0f, 0f, 1f);
                            else if (strength == 2)
                                emission = Color.gray;
                            else
                                emission = new Color(0f, 2f, 2f, 1f);
                            mats[2].SetColor("_EmissionColor", emission);
                            mr.materials = mats;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] wave color: {ex.Message}");
            }

            try
            {
                var videoGo = ArcadeLuaFind.ResolveNamedTarget(reinf, "VideoPlayer");
                var vp = videoGo != null ? videoGo.GetComponent<VideoPlayer>() : null;
                if (vp == null)
                {
                    Plugin.logger.LogWarning("[ArcadeDropSync] VideoPlayer missing");
                    return;
                }

                string clipName = strength == 1 ? "Strength1Video"
                    : strength == 2 ? "Strength2Video" : "Strength3Video";
                var clipObj = ArcadeLuaFind.ResolveNamedTargetValue(reinf, clipName);
                if (clipObj is VideoClip clip)
                    vp.clip = clip;
                else
                    Plugin.logger.LogWarning($"[ArcadeDropSync] video clip '{clipName}' unresolved ({clipObj?.GetType().Name ?? "null"})");

                vp.playbackSpeed = strength == 1 ? 3f : 1f;
                vp.Play();
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] video: {ex.Message}");
            }
        }

        internal static void ShowStrengthTextImmediate(ScriptedBehaviour reinf, int strength)
        {
            string target = strength == 3 ? "Strength5Text"
                : strength == 2 ? "Strength3Text" : "Strength1Text";
            try
            {
                var go = ArcadeLuaFind.ResolveNamedTarget(reinf, target);
                if (go != null)
                    go.SetActive(true);
                else
                    Plugin.logger.LogWarning($"[ArcadeDropSync] strength text '{target}' missing");
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] ShowStrengthTextImmediate: {ex.Message}");
            }
        }

        internal static void PlayRadioSound(ScriptedBehaviour reinf, int strength)
        {
            try
            {
                var scopeGo = ArcadeLuaFind.ResolveNamedTarget(reinf, "OscilloscopeObject");
                if (scopeGo == null)
                    return;
                var bank = scopeGo.GetComponent<SoundBank>();
                if (bank == null)
                    return;
                int mod = (strength - 1) * 3;
                int soundIndex = UnityEngine.Random.Range(1, 4) + mod;
                bank.PlaySoundBank(soundIndex - 1);
            }
            catch (Exception ex)
            {
                Plugin.logger.LogWarning($"[ArcadeDropSync] radio sound: {ex.Message}");
            }
        }

        internal static void HideStrengthTexts(ScriptedBehaviour reinf)
        {
            foreach (var name in new[] { "Strength1Text", "Strength3Text", "Strength5Text" })
            {
                try
                {
                    var go = ArcadeLuaFind.ResolveNamedTarget(reinf, name);
                    if (go != null)
                        go.SetActive(false);
                }
                catch { /* ignore */ }
            }
        }

        internal static void EnsureReinforcementShellActive()
        {
            var mgr = ArcadeLuaFind.FindGoByNameOrAlias(
                "ReinfocementManager", "ReinforcementManager", "ReinforcementsManager");
            if (mgr != null)
                ArcadeLuaFind.ActivateHierarchy(mgr);

            var reinf = ArcadeLuaFind.FindByBehaviour("ReinforcementsCategory")
                ?? ArcadeLuaFind.FindWithMethod("Randomize");
            if (reinf != null)
                ArcadeLuaFind.ActivateHierarchy(reinf.gameObject);
        }

        internal static int UnsavedToStrength(int unsaved)
        {
            if (unsaved == 1) return 1;
            if (unsaved == 2) return 2;
            if (unsaved == 4) return 3;
            return 0;
        }
    }
}

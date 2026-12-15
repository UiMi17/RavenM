using System;
using HarmonyLib;
using Lua;
using MoonSharp.Interpreter;
using Ravenfield.Campaign;
using Ravenfield.Trigger;

namespace RavenM.Arcade
{
    /// <summary>
    /// Block guest-local roll and shop mutations; host SaveData is authoritative
    /// </summary>
    [HarmonyPatch(typeof(ScriptedBehaviour), nameof(ScriptedBehaviour.Call))]
    public static class ArcadeGuestRollGuard
    {
        static bool Prefix(ScriptedBehaviour __instance, string name, object[] args, ref DynValue __result)
        {
            if (ArcadeSession.AllowHostUiRebuild)
                return true;

            if (name == "SpawnCards"
                && ArcadeSession.MetaSyncActive
                && ArcadeSession.IsNonHostClient())
            {
                ArcadeDropSync.RunHostAuthSpawnCards(__instance);
                __result = DynValue.Nil;
                return false;
            }

            if (!ShouldBlockRoll(name) && !ShouldBlockShopAction(__instance, name)
                && !ShouldBlockCategoryConfirm(__instance, name))
            {
                if ((name == "SetupShop" || name == "RollItem") && ShouldBlockGuestShopMutations(__instance))
                {
                    Plugin.logger.LogInfo(
                        $"[ArcadeGuestRollGuard] blocked Call {name} on {__instance?.gameObject?.name} (await host-auth)");
                    __result = DynValue.Nil;
                    return false;
                }
                return true;
            }

            Plugin.logger.LogInfo($"[ArcadeGuestRollGuard] blocked Call {name} on {__instance?.gameObject?.name}");
            __result = DynValue.Nil;
            return false;
        }

        static void Postfix(ScriptedBehaviour __instance, string name, object[] args)
        {
            if (name != "SelectPlate")
                return;
            if (!ArcadeSession.MetaSyncActive)
                return;
            if (IngameNetManager.instance == null || !IngameNetManager.instance.IsHost)
                return;
            if (args == null || args.Length < 1 || args[0] == null)
                return;

            int index;
            try
            {
                object a0 = args[0];
                if (a0 is DynValue dv)
                {
                    if (dv.Type != DataType.Number)
                        return;
                    index = (int)dv.Number;
                }
                else if (a0 is double d)
                    index = (int)d;
                else if (a0 is float f)
                    index = (int)f;
                else if (a0 is int i)
                    index = i;
                else
                    index = Convert.ToInt32(a0);
            }
            catch
            {
                return;
            }

            ArcadeDropSync.NotifyHostCarouselPlate(index);
        }

        internal static bool ShouldBlockRoll(string functionName)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return false;
            if (ArcadeSession.AllowHostUiRebuild)
                return false;
            if (string.IsNullOrEmpty(functionName))
                return false;
            return functionName == "RollEquipment"
                || functionName == "SetupVars"
                || functionName == "PickVehicle"
                || functionName == "RollVehicle"
                || functionName == "SaveUnlockedVehicle"
                || functionName == "SelectPlate"
                || functionName == "Reroll"
                || functionName == "Randomize";
        }

        static bool ShouldBlockShopAction(ScriptedBehaviour sb, string functionName)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return false;
            if (ArcadeSession.AllowHostUiRebuild)
                return false;
            if (functionName != "BuyItem" && functionName != "RerollShop" && functionName != "Continue")
                return false;
            return ArcadeLuaFind.MatchesBehaviour(sb, "ShopMenu")
                || (sb != null && ArcadeLuaFind.SafeHasMethod(sb, "SetupShop"));
        }

        static bool ShouldBlockCategoryConfirm(ScriptedBehaviour sb, string functionName)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return false;
            if (ArcadeSession.AllowHostUiRebuild)
                return false;
            if (functionName != "Confirm")
                return false;
            return ArcadeLuaFind.MatchesBehaviour(sb, "ReinforcementsCategory")
                || ArcadeLuaFind.MatchesBehaviour(sb, "VehicleCategory")
                || (sb != null && ArcadeLuaFind.SafeHasMethod(sb, "Randomize"))
                || (sb != null && ArcadeLuaFind.SafeHasMethod(sb, "SpawnVehicle"));
        }

        static bool ShouldBlockGuestShopMutations(ScriptedBehaviour sb)
        {
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return false;
            if (ArcadeSession.AllowHostUiRebuild)
                return false;
            return ArcadeLuaFind.MatchesBehaviour(sb, "ShopMenu")
                || (sb != null && ArcadeLuaFind.SafeHasMethod(sb, "SetupShop"));
        }
    }

    /// <summary>
    /// Defer guest ShopMenu Start until host SavedShop* is ready
    /// </summary>
    [HarmonyPatch(typeof(ScriptedBehaviour), "Start")]
    public static class ArcadeGuestShopMenuStartGuard
    {
        static bool Prefix(ScriptedBehaviour __instance)
        {
            if (__instance == null)
                return true;
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return true;
            if (ArcadeSession.AllowHostUiRebuild)
                return true;
            if (!ArcadeLuaFind.MatchesBehaviour(__instance, "ShopMenu")
                && !ArcadeLuaFind.SafeHasMethod(__instance, "SetupShop"))
                return true;

            Plugin.logger.LogInfo(
                $"[ArcadeGuestRollGuard] deferred ShopMenu Start on {__instance.gameObject?.name} (await host SavedShop*)");
            return false;
        }
    }

    /// <summary>
    /// Redirect guest TriggerScriptedFunction SpawnCards to host-auth PlayDraw
    /// </summary>
    [HarmonyPatch(typeof(TriggerScriptedFunction), "OnTriggered")]
    public static class ArcadeGuestTriggerScriptedRollGuard
    {
        static bool Prefix(TriggerScriptedFunction __instance)
        {
            if (__instance == null)
                return true;

            string fn = null;
            try { fn = __instance.functionName; }
            catch { return true; }

            if (string.Equals(fn, "SpawnCards", StringComparison.Ordinal)
                && ArcadeSession.MetaSyncActive
                && ArcadeSession.IsNonHostClient()
                && !ArcadeSession.AllowHostUiRebuild)
            {
                ScriptedBehaviour target = null;
                try { target = __instance.scriptedBehaviour; }
                catch { /* ignore */ }
                Plugin.logger.LogInfo(
                    $"[ArcadeGuestRollGuard] redirect TriggerScriptedFunction SpawnCards on {__instance.gameObject?.name}");
                ArcadeDropSync.RunHostAuthSpawnCards(target);
                return false;
            }

            if (!ArcadeGuestRollGuard.ShouldBlockRoll(fn))
                return true;

            Plugin.logger.LogInfo(
                $"[ArcadeGuestRollGuard] blocked TriggerScriptedFunction {fn} on {__instance.gameObject?.name}");
            return false;
        }
    }

    /// <summary>
    /// Before Lua FixedUpdate: guests cannot applyBrakes via Jump/Fire
    /// </summary>
    [HarmonyPatch(typeof(ScriptedBehaviour), "FixedUpdate")]
    public static class ArcadeGuestCarouselBrakeGuard
    {
        static void Prefix(ScriptedBehaviour __instance)
        {
            if (__instance == null)
                return;
            if (!ArcadeSession.MetaSyncActive || !ArcadeSession.IsNonHostClient())
                return;
            if (ArcadeSession.AllowHostUiRebuild)
                return;
            if (!ArcadeLuaFind.MatchesBehaviour(__instance, "VehiclePlateCarousel")
                && !ArcadeLuaFind.SafeHasMethod(__instance, "SelectPlate"))
                return;

            ArcadeLuaFind.SetSelfBool(__instance, "allowApplyBrakes", false);

            if (ArcadeDropSync.HostDrivenBrake)
            {
                ArcadeLuaFind.SetSelfBool(__instance, "applyBrakes", true);
                ArcadeDropSync.HoldGuestSelectPlateUntilHost(__instance);
                return;
            }

            DynValue brakes = ArcadeLuaFind.GetSelfField(__instance, "applyBrakes");
            if (brakes != null && brakes.Type == DataType.Boolean && brakes.Boolean)
                ArcadeLuaFind.SetSelfBool(__instance, "applyBrakes", false);
        }
    }

    /// <summary>
    /// Stamp host carousel_pick on Meta and start guest host-driven brake
    /// </summary>
    [HarmonyPatch(typeof(TriggerScriptedSignal), nameof(TriggerScriptedSignal.SendGlobalNamedSignal), typeof(string))]
    public static class ArcadeCarouselPickSignalPatch
    {
        static void Postfix(string name, bool __result)
        {
            if (string.IsNullOrEmpty(name))
                return;
            if (!string.Equals(name, "play carousel_pick", System.StringComparison.Ordinal))
                return;
            if (!ArcadeSession.MetaSyncActive)
                return;

            if (IngameNetManager.instance != null && IngameNetManager.instance.IsHost)
            {
                ArcadeDropSync.NotifyHostCarouselPick();
                return;
            }

            if (ArcadeSession.IsNonHostClient())
                ArcadeDropSync.BeginHostDrivenBrake();
        }
    }
}
